using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Monta.Cli.Auth;
using Monta.Cli.Commands;
using Monta.Cli.Output;
using Monta.Cli.Storage;
using Monta.Core;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Monta.Cli;

internal static class CliApplication
{
    internal static async Task<int> RunAsync(
        string[] args,
        HttpClient http,
        string storageDirectory,
        Func<string, string?> environment,
        TextWriter stdout,
        TextWriter stderr,
        bool interactive,
        TimeProvider clock,
        CancellationToken ct,
        INativeTokenStore? nativeStore = null
    )
    {
        var (json, commandArgs) = ParseOutputOption(args);

        using var buffer = new StringWriter();
        var console = AnsiConsole.Create(
            new AnsiConsoleSettings
            {
                Ansi = json ? AnsiSupport.No : AnsiSupport.Detect,
                Interactive =
                    json || !interactive ? InteractionSupport.No : InteractionSupport.Detect,
                Out = new AnsiConsoleOutput(json ? buffer : stdout),
            }
        );
        var output = new CommandOutput(json, interactive, stdout, stderr, console);
        var services = new ServiceCollection()
            .AddSingleton(http)
            .AddSingleton(environment)
            .AddSingleton(clock)
            .AddSingleton(new LocalStore(storageDirectory))
            .AddSingleton(output)
            .AddSingleton<MontaAuthClient>()
            .AddSingleton<LocalAuth>()
            .AddSingleton<IMontaTokenProvider>(sp => sp.GetRequiredService<LocalAuth>())
            .AddSingleton<MontaClient>()
            .AddSingleton<ControlAction>();
        if (nativeStore is not null)
            services.AddSingleton(nativeStore);
        var app = new CommandApp(new Registrar(services));
        Configure(app, console);
        return await ExecuteAsync(app, commandArgs, output, json ? buffer : null, ct);
    }

    private static (bool Json, string[] Args) ParseOutputOption(string[] args)
    {
        var optionEnd = Array.IndexOf(args, "--");
        if (optionEnd < 0)
            optionEnd = args.Length;
        var json = args.Take(optionEnd).Contains("--json", StringComparer.Ordinal);
        return (json, args.Where((arg, index) => arg != "--json" || index >= optionEnd).ToArray());
    }

    private static async Task<int> ExecuteAsync(
        CommandApp app,
        string[] args,
        CommandOutput output,
        StringWriter? help,
        CancellationToken ct
    )
    {
        try
        {
            var code = await app.RunAsync(args, ct);
            if (code != 0 && !output.Written)
                return output.Failure(
                    2,
                    new("invalid_arguments", "Invalid command or arguments. See monta --help.")
                );
            return help is not null && !output.Written
                ? output.Data(new { Text = help.ToString() })
                : code;
        }
        catch (Exception ex)
        {
            return output.Failure(ex);
        }
    }

    private static void Configure(CommandApp app, IAnsiConsole console)
    {
        app.Configure(config =>
        {
            config.SetApplicationName("monta");
            config.SetApplicationVersion(
                typeof(CliApplication)
                    .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                    .InformationalVersion.Split('+')[0]
            );
            config.ConfigureConsole(console);
            config.SetHelpProvider(new CliHelpProvider(config.Settings));
            config.Settings.MaximumIndirectExamples = 0;
            config.Settings.ValidateExamples = true;
            config.AddExample("auth", "login");
            config.AddExample("charge-points", "list");
            config.AddExample("charges", "list", "--help");
            config.PropagateExceptions();
            config.AddBranch("auth", auth =>
            {
                auth.SetDescription(
                    "Manage local authentication and inspect the current application and scopes."
                );
                auth.AddExample("auth", "status");
                auth.AddExample("auth", "me", "--json");
                auth.AddCommand<Login>("login")
                    .WithDescription(
                        "Authenticate with client credentials and save encrypted tokens locally."
                    )
                    .WithExample("auth", "login")
                    .WithExample("auth", "login", "--json");
                auth.AddCommand<Commands.Status>("status")
                    .WithDescription(
                        "Show authentication state, token expiry, key provider, and the saved charge ID."
                    )
                    .WithExample("auth", "status");
                auth.AddCommand<Me>("me")
                    .WithDescription("Query the current application's details and granted scopes.")
                    .WithExample("auth", "me", "--json");
                auth.AddCommand<Logout>("logout")
                    .WithDescription(
                        "Clear local credentials and the saved charge ID without revoking remote tokens."
                    )
                    .WithExample("auth", "logout");
            });
            config.AddBranch("charge-points", points =>
            {
                points.SetDescription("Discover charge points (chargers) and inspect one by ID.");
                points.AddExample("charge-points", "list");
                points
                    .AddCommand<ChargePointList>("list")
                    .WithDescription(
                        "List charge points available to the authenticated application."
                    )
                    .WithExample("charge-points", "list")
                    .WithExample("charge-points", "list", "--all", "--json");
                points
                    .AddCommand<ChargePointGet>("get")
                    .WithDescription("Show details for a charge point by ID.")
                    .WithExample("charge-points", "get", "12345");
            });
            config.AddBranch("charges", charges =>
            {
                charges.SetDescription(
                    "Inspect charging sessions and energy intervals; start/stop perform real charging actions."
                );
                charges.AddExample("charges", "list");
                charges.AddExample("charges", "get", "67890");
                charges
                    .AddCommand<ChargeList>("list")
                    .WithDescription(
                        "List charging sessions, optionally filtered by charge point and creation time."
                    )
                    .WithExample(
                        "charges",
                        "list",
                        "--charge-point-id",
                        "12345",
                        "--from",
                        "2026-01-01T00:00:00Z",
                        "--page",
                        "0",
                        "--per-page",
                        "10"
                    )
                    .WithExample("charges", "list", "--all", "--json");
                charges
                    .AddCommand<ChargeGet>("get")
                    .WithDescription(
                        "Show a charging session's details and reported state by charge ID."
                    )
                    .WithExample("charges", "get", "67890", "--json");
                charges
                    .AddCommand<ConsumptionGet>("consumption")
                    .WithDescription(
                        "Show a charging session's energy consumption in time intervals."
                    )
                    .WithExample("charges", "consumption", "67890", "--interval", "900");
                charges
                    .AddCommand<Start>("start")
                    .WithDescription("Request charging on an explicitly selected charge point.")
                    .WithExample("charges", "start", "--charge-point-id", "12345")
                    .WithExample(
                        "charges",
                        "start",
                        "--charge-point-id",
                        "12345",
                        "--yes",
                        "--json"
                    );
                charges
                    .AddCommand<Stop>("stop")
                    .WithDescription("Request stopping an explicitly selected charging session.")
                    .WithExample("charges", "stop", "--charge-id", "67890")
                    .WithExample("charges", "stop", "--charge-id", "67890", "--yes", "--json");
            });
            config.AddBranch("wallet", wallet =>
            {
                wallet.SetDescription("Read paginated wallet transactions.");
                wallet.AddExample("wallet", "transactions", "--page", "0");
                wallet
                    .AddCommand<WalletList>("transactions")
                    .WithDescription(
                        "List wallet transactions available to the authenticated application."
                    )
                    .WithExample("wallet", "transactions", "--page", "0", "--per-page", "10")
                    .WithExample("wallet", "transactions", "--all", "--json");
            });
        });
    }

    private sealed class Registrar(IServiceCollection services) : ITypeRegistrar
    {
        public void Register(Type service, Type implementation) =>
            services.AddTransient(service, implementation);

        public void RegisterInstance(Type service, object implementation) =>
            services.AddSingleton(service, implementation);

        public void RegisterLazy(Type service, Func<object> factory) =>
            services.AddSingleton(service, _ => factory());

        public ITypeResolver Build() => new Resolver(services.BuildServiceProvider());
    }

    private sealed class Resolver(ServiceProvider provider) : ITypeResolver, IDisposable
    {
        public object? Resolve(Type? type) => type is null ? null : provider.GetService(type);

        public void Dispose() => provider.Dispose();
    }
}
