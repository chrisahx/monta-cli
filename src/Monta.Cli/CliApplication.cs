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
            config.PropagateExceptions();
            config.AddBranch("auth", auth =>
            {
                auth.AddCommand<Login>("login")
                    .WithDescription("Exchange client credentials and securely save tokens.");
                auth.AddCommand<Commands.Status>("status")
                    .WithDescription("Show local authentication and the latest saved charge ID.");
                auth.AddCommand<Me>("me")
                    .WithDescription("Show application information and scopes.");
                auth.AddCommand<Logout>("logout")
                    .WithDescription("Remove local credentials without revoking remote tokens.");
            });
            config.AddBranch("charge-points", points =>
            {
                points.AddCommand<ChargePointList>("list").WithDescription("List charge points.");
                points
                    .AddCommand<ChargePointGet>("get")
                    .WithDescription("Get a charge point by ID.");
            });
            config.AddBranch("charges", charges =>
            {
                charges.AddCommand<ChargeList>("list").WithDescription("List charging sessions.");
                charges
                    .AddCommand<ChargeGet>("get")
                    .WithDescription("Get a charging session by ID.");
                charges
                    .AddCommand<ConsumptionGet>("consumption")
                    .WithDescription("Get OCPP energy intervals for a session.");
                charges
                    .AddCommand<Start>("start")
                    .WithDescription("Request a charge on the specified charge point.");
                charges
                    .AddCommand<Stop>("stop")
                    .WithDescription("Request a stop on the specified charge session.");
            });
            config.AddBranch("wallet", wallet =>
            {
                wallet
                    .AddCommand<WalletList>("transactions")
                    .WithDescription("List wallet transactions.");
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
