using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Cli.Help;
using Spectre.Console.Rendering;

namespace Monta.Cli;

// Keep summaries/examples in Spectre's command model. Only the root introduction and
// extended leaf notes need customization; all other rendering remains Spectre's.
internal sealed class CliHelpProvider(ICommandAppSettings settings) : HelpProvider(settings)
{
    private const string ReadPages =
        "Returns one page by default, not the complete history. Use --all to fetch every page; results are not an atomic snapshot.";

    private const string Control =
        "Interactive use asks for confirmation unless --yes is supplied. JSON/noninteractive use requires --yes.\n"
        + "Acceptance is not a guarantee of physical energy delivery or cessation. Inspect the returned chargeId and the result of one follow-up state check.\n"
        + "An accepted action may return warnings with exit 0 if a follow-up check or local write fails. Do not replay an accepted action.\n"
        + "An unknown outcome returns exit 4. Inspect the session before taking further action; do not blindly retry.";

    private static readonly IReadOnlyDictionary<(string? Group, string Command), string> Notes =
        new Dictionary<(string?, string), string>
        {
            [("auth", "login")] =
                "Interactive login hides both credential inputs. For automated login (including the --json example), inject MONTA_CLIENT_ID and MONTA_CLIENT_SECRET from a secret manager. Client credentials are exchanged for tokens but are not saved.\n"
                + "Unset MONTA_ACCESS_TOKEN before saving a local login. New logins prefer the OS vault, falling back to a private file key with a warning; file-backed protection is weaker. See the README Authentication section for storage risks and MONTA_ENCRYPTION_KEY overrides.",
            [("auth", "status")] =
                "Reads local authentication state without calling Monta; this is not proof of remote token validity or permissions. With MONTA_ACCESS_TOKEN, reports environment-token mode rather than local token expiry. The saved charge ID is a recovery hint, never an implicit stop target.",
            [("auth", "me")] =
                "Calls Monta using the active authentication source to inspect the application and its permissions. Unlike auth status, this is a live API request.",
            [("auth", "logout")] =
                "Removes local credentials, the recovery pointer, and the associated CLI-managed key. Does not unset MONTA_ACCESS_TOKEN or delete an external key. Local cleanup is not secure erasure and does not revoke tokens remotely.",
            [("charge-points", "list")] = ReadPages,
            [("charges", "list")] =
                ReadPages
                + "\n"
                + "Without --charge-point-id, history is scoped to the application's user; with it, results may include other users' sessions.\n"
                + "Date bounds are inclusive and filter session creation time, not energy delivery. Use ISO 8601 UTC (Z or +00:00); nonzero offsets are rejected. Convert local calendar boundaries to UTC before filtering.\n"
                + "Missing cost is not zero. Interpret monetary values with their currencies; API cost is not necessarily household electricity cost.",
            [("charges", "get")] =
                "Use the session ID returned by start or charges list to inspect accepted or unknown action outcomes. Reported state is not independent physical verification.",
            [("charges", "consumption")] =
                "Requires a supported Monta-connected OCPP integration. Unavailable interval values are not estimated. The ID is a charging-session ID, not a charge-point ID.",
            [("charges", "start")] =
                Control
                + "\n"
                + "Keep the returned session ID. A saved login also attempts to save it as a recovery pointer; stateless environment-token mode does not. Inspect with monta charges get <charge-id>, or monta charges list --charge-point-id <id> if the session ID is unknown.",
            [("charges", "stop")] =
                Control
                + "\n"
                + "Supply the session ID explicitly; the saved ID is never used automatically. Inspect with monta charges get <charge-id> before further action.",
            [("wallet", "transactions")] =
                ReadPages
                + "\nInterpret monetary values with their currencies; do not sum different currencies together.",
        };

    public override IEnumerable<IRenderable> GetHeader(ICommandModel model, ICommandInfo? command)
    {
        if (command is null)
        {
            yield return new Text(
                "Read Monta chargers, charging sessions, energy intervals, and wallet transactions; explicitly request charging actions.\n\n"
            );
        }
        foreach (var item in base.GetHeader(model, command))
            yield return item;
    }

    public override IEnumerable<IRenderable> GetExamples(ICommandModel model, ICommandInfo? command)
    {
        if (command?.Parent?.Name == "charges" && command.Name is "start" or "stop")
        {
            yield return new Text(
                "REAL ACTION: These examples send charging requests, including those with --yes. IDs are illustrative; replace them only when you intend to act.\n\n"
            );
        }
        foreach (var item in base.GetExamples(model, command))
            yield return item;
    }

    public override IEnumerable<IRenderable> GetFooter(ICommandModel model, ICommandInfo? command)
    {
        foreach (var item in base.GetFooter(model, command))
            yield return item;

        if (command is null)
        {
            yield return new Text(
                "\nUse monta <group> --help or monta <group> <command> --help for details.\n"
                    + "Run monta auth login for persistent authentication, or inject MONTA_ACCESS_TOKEN for stateless use (not saved or refreshed). Automated login uses MONTA_CLIENT_ID and MONTA_CLIENT_SECRET.\n"
                    + "Use --json for automation: one success/error envelope, no ANSI or CLI prompts. Help text is returned in data.text. Charging actions require --yes in JSON/noninteractive mode.\n"
                    + "See the README Authentication and JSON contract sections for credential storage, output fields, and exit codes.\n"
            );
        }
        else if (Notes.TryGetValue((command.Parent?.Name, command.Name), out var notes))
        {
            yield return new Text($"\nNOTES:\n{notes}\n");
        }
    }
}
