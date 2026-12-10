#!/usr/bin/env bash
set -euo pipefail

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
packages=${1:-"$temp/packages"}
mkdir -p "$packages"
packages=$(cd -- "$packages" && pwd)
version=0.1.0-smoke

dotnet pack "$root/src/Monta.Core/Monta.Core.csproj" -c Release -o "$packages" -p:PackageVersion="$version"
dotnet pack "$root/src/Monta.Cli/Monta.Cli.csproj" -c Release -o "$packages" -p:PackageVersion="$version"

# Restore exclusively from these build artifacts with an isolated package cache.
export NUGET_PACKAGES="$temp/cache"
mkdir "$temp/tool-source"
cp "$packages/Monta.Cli.$version.nupkg" "$temp/tool-source/"
dotnet tool install Monta.Cli --tool-path "$temp/tools" --source "$temp/tool-source" --version "$version"
"$temp/tools/monta" --help > "$temp/help.txt"
grep -q 'charge-points' "$temp/help.txt"
env -u MONTA_ACCESS_TOKEN HOME="$temp" XDG_DATA_HOME="$temp/state" "$temp/tools/monta" auth status --json |
    python3 -c 'import json,sys; assert json.load(sys.stdin)["data"]["state"] == "signed_out"'
MONTA_ACCESS_TOKEN=fixture-token "$temp/tools/monta" auth status --json |
    python3 -c 'import json,sys; assert json.load(sys.stdin)["data"]["state"] == "environment"'
result=0
"$temp/tools/monta" charges start --charge-point-id 1 --json > "$temp/error.json" || result=$?
test "$result" = 2
python3 -c 'import json,sys; assert json.load(sys.stdin)["error"]["code"] == "invalid_arguments"' < "$temp/error.json"

dotnet new console -f net10.0 -o "$temp/consumer" --no-restore
dotnet add "$temp/consumer/consumer.csproj" package Monta.Core --version "$version" --no-restore
cat > "$temp/consumer/Program.cs" <<'CS'
using System.Net;
using Monta.Core;

using var http = new HttpClient(new FakeApi());
var page = await new MontaClient(http, new TestToken()).ListChargePointsAsync();
return page.Data.Count == 0 ? 0 : 1;

sealed class TestToken : IMontaTokenProvider
{
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult("mock");
}

sealed class FakeApi : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri?.AbsolutePath != "/api/v1/charge-points" ||
            request.Headers.Authorization?.Parameter != "mock")
            throw new InvalidOperationException("Unexpected request.");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"data":[],"meta":{"currentPage":0,"perPage":10,"itemCount":0,"totalPageCount":0,"totalItemCount":0}}
                """)
        });
    }
}
CS
dotnet restore "$temp/consumer/consumer.csproj" --source "$packages"
dotnet run --project "$temp/consumer/consumer.csproj" --no-restore
