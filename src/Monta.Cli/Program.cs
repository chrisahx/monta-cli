using Monta.Cli;

using var cancel = new CancellationTokenSource();
ConsoleCancelEventHandler handler = (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};
Console.CancelKeyPress += handler;
try
{
    var userData = Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolderOption.DoNotVerify
    );
    if (string.IsNullOrEmpty(userData))
        userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local",
            "share"
        );

    using var http = new HttpClient(
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
    )
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    return await CliApplication.RunAsync(
        args,
        http,
        Environment.GetEnvironmentVariable("MONTA_DATA_DIR") is { Length: > 0 } directory
            ? directory
            : Path.Combine(userData, "monta-cli"),
        Environment.GetEnvironmentVariable,
        Console.Out,
        Console.Error,
        !Console.IsInputRedirected && !Console.IsOutputRedirected,
        TimeProvider.System,
        cancel.Token
    );
}
finally
{
    Console.CancelKeyPress -= handler;
}
