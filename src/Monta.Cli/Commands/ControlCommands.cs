using System.ComponentModel;
using Monta.Cli.Auth;
using Monta.Cli.Output;
using Monta.Cli.Storage;
using Monta.Core;
using Monta.Core.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Monta.Cli.Commands;

internal class ControlSettings : Settings
{
    [Description(
        "Confirm this real charging action without a CLI prompt. Required in JSON/noninteractive mode; does not bypass API permissions."
    )]
    [CommandOption("--yes")]
    public bool Yes { get; init; }
}

internal sealed class StartSettings : ControlSettings
{
    [Description(
        "Required positive 64-bit charger ID on which to request charging. Find it with monta charge-points list."
    )]
    [CommandOption("--charge-point-id <ID>")]
    public long ChargePointId { get; init; }
}

internal sealed class StopSettings : ControlSettings
{
    [Description(
        "Required positive 64-bit session ID to stop, not charger ID. Never inferred from the saved ID."
    )]
    [CommandOption("--charge-id <ID>")]
    public long ChargeId { get; init; }
}

internal sealed class Start(ControlAction action) : AsyncCommand<StartSettings>
{
    public override Task<int> ExecuteAsync(
        CommandContext context,
        StartSettings settings,
        CancellationToken ct
    )
    {
        Settings.RequireId(settings.ChargePointId, "--charge-point-id");
        return action.RunAsync(new ActionTarget(settings.ChargePointId, null), settings.Yes, ct);
    }
}

internal sealed class Stop(ControlAction action) : AsyncCommand<StopSettings>
{
    public override Task<int> ExecuteAsync(
        CommandContext context,
        StopSettings settings,
        CancellationToken ct
    )
    {
        Settings.RequireId(settings.ChargeId, "--charge-id");
        return action.RunAsync(new ActionTarget(null, settings.ChargeId), settings.Yes, ct);
    }
}

internal sealed record ActionTarget(long? ChargePointId, long? ChargeId)
{
    internal string Description =>
        ChargePointId is long charger
            ? $"Start charging on charge point {charger}"
            : $"Stop charge {ChargeId}";
}

internal sealed record ActionResult(
    bool Accepted,
    long ChargeId,
    long? ChargePointId,
    string? ReturnedState,
    string? ObservedState,
    bool StateConfirmed,
    bool? RecoveryPointerSaved,
    IReadOnlyList<CliError> Warnings
);

internal sealed class ControlAction(
    MontaClient client,
    LocalAuth auth,
    LocalStore store,
    CommandOutput output
)
{
    internal async Task<int> RunAsync(ActionTarget target, bool yes, CancellationToken ct)
    {
        if (!yes)
            await ConfirmAsync(target, ct);

        Charge receipt;
        try
        {
            receipt = target.ChargePointId is long charger
                ? await client.StartChargeAsync(charger, ct)
                : await client.StopChargeAsync(target.ChargeId!.Value, ct);
        }
        catch (MontaApiException ex) when (ex.OutcomeUnknown)
        {
            return output.Failure(
                4,
                CommandOutput.ApiError(
                    ex,
                    "outcome_unknown",
                    $"{target.Description}: outcome unknown. Inspect charges with 'monta charges get' or 'monta charges list' before taking further action."
                ) with
                {
                    ChargeId = target.ChargeId,
                    ChargePointId = target.ChargePointId,
                }
            );
        }

        var result = await VerifyAsync(target, receipt, ct);
        return output.Data(result, () => RenderAccepted(result));
    }

    private void RenderAccepted(ActionResult result)
    {
        output.Console.WriteLine($"Monta accepted the action for charge {result.ChargeId}.");
        output.Table(
            ["Returned state", "Observed state", "Requested state observed"],
            [
                new[]
                {
                    result.ReturnedState,
                    result.ObservedState,
                    result.StateConfirmed ? "yes" : "no",
                },
            ]
        );
        foreach (var warning in result.Warnings)
            output.Console.WriteLine(warning.Message);
    }

    private async Task ConfirmAsync(ActionTarget target, CancellationToken ct)
    {
        if (!output.Interactive)
            throw new InvalidArgumentsException(
                "Pass --yes to confirm a charging action in JSON or noninteractive mode."
            );
        var prompt = new ConfirmationPrompt($"{target.Description}?") { DefaultValue = false };
        if (!await output.Console.PromptAsync(prompt, ct))
            throw new InvalidArgumentsException("Charging action declined; no request was sent.");
    }

    private async Task<ActionResult> VerifyAsync(
        ActionTarget target,
        Charge receipt,
        CancellationToken ct
    )
    {
        var warnings = new List<CliError>();
        var chargeId = target.ChargeId ?? receipt.Id;
        var pointerSaved = await SavePointerAsync(target, chargeId, warnings, ct);
        var observed = await ObserveAsync(chargeId, warnings, ct);
        var confirmed = target.ChargeId is null
            ? observed == "charging"
            : observed is "stopped" or "completed";
        return new(
            true,
            chargeId,
            target.ChargePointId ?? receipt.ChargePointId,
            receipt.State,
            observed,
            confirmed,
            pointerSaved,
            warnings
        );
    }

    private async Task<bool?> SavePointerAsync(
        ActionTarget target,
        long id,
        List<CliError> warnings,
        CancellationToken ct
    )
    {
        if (target.ChargePointId is not long charger || auth.IsStateless)
            return null;
        try
        {
            await store.RememberChargeAsync(charger, id, ct);
            return true;
        }
        catch (Exception)
        {
            warnings.Add(
                new(
                    "pointer_not_saved",
                    "Action accepted; could not save the local recovery pointer. Keep the returned charge ID."
                )
            );
            return false;
        }
    }

    private async Task<string?> ObserveAsync(long id, List<CliError> warnings, CancellationToken ct)
    {
        try
        {
            var session = await client.GetChargeAsync(id, ct);
            if (session.Id == id && !string.IsNullOrWhiteSpace(session.State))
                return session.State;
        }
        catch (MontaApiException ex)
        {
            warnings.Add(
                CommandOutput.ApiError(
                    ex,
                    "state_check_failed",
                    "Action accepted; could not check session state. Inspect the returned charge ID."
                )
            );
            return null;
        }
        catch (Exception)
        {
            // A cancellation or local authentication failure cannot undo the accepted action.
        }
        warnings.Add(
            new(
                "state_check_failed",
                "Action accepted; session state was not verified. Inspect the returned charge ID."
            )
        );
        return null;
    }
}
