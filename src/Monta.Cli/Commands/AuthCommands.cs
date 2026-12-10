using Monta.Cli.Auth;
using Monta.Cli.Output;
using Monta.Core;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Monta.Cli.Commands;

internal sealed class Login(LocalAuth auth, CommandOutput output, Func<string, string?> environment)
    : AsyncCommand<Settings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken ct
    )
    {
        if (auth.IsStateless)
            throw new LoginRequiredException(
                "Unset MONTA_ACCESS_TOKEN before saving a local login."
            );

        var id = await ReadSecretAsync("MONTA_CLIENT_ID", "Client ID", ct);
        var secret = await ReadSecretAsync("MONTA_CLIENT_SECRET", "Client secret", ct);
        var status = await auth.LoginAsync(id, secret, ct);
        return output.Data(status, () =>
        {
            if (status.Warnings is { } warnings)
                foreach (var warning in warnings)
                    output.Console.WriteLine($"Warning: {warning.Message}");
            output.Console.WriteLine($"Logged in locally (key provider: {status.KeyProvider}).");
        });
    }

    private async Task<string> ReadSecretAsync(string variable, string prompt, CancellationToken ct)
    {
        if (environment(variable) is { } value && !string.IsNullOrWhiteSpace(value))
            return value;
        if (!output.Interactive)
            throw new LoginRequiredException(
                "Set MONTA_CLIENT_ID and MONTA_CLIENT_SECRET for noninteractive login."
            );
        return await output.Console.PromptAsync(new TextPrompt<string>(prompt).Secret(null), ct);
    }
}

internal sealed class Status(LocalAuth auth, CommandOutput output) : AsyncCommand<Settings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken ct
    ) => output.Data(await auth.StatusAsync(ct));
}

internal sealed class Me(MontaAuthClient auth, LocalAuth tokens, CommandOutput output)
    : AsyncCommand<Settings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken ct
    ) => output.Data(await auth.GetApplicationAsync(tokens, ct));
}

internal sealed class Logout(LocalAuth auth, CommandOutput output) : AsyncCommand<Settings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        Settings settings,
        CancellationToken ct
    )
    {
        var status = await auth.LogoutAsync(ct);
        return output.Data(new { status.State, RemoteRevocation = false }, () =>
            output.Console.WriteLine(
                status.State == "environment"
                    ? "Local credentials cleared. MONTA_ACCESS_TOKEN is still set; no remote tokens were revoked."
                    : "Local credentials cleared. No remote tokens were revoked."
            )
        );
    }
}
