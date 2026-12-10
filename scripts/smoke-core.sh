#!/usr/bin/env bash
# Pack Core (optionally), then restore it with no CLI package or shared NuGet cache.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
version=${1:-0.1.0-smoke}
packages=${2:-"$temp/packages"}
mkdir -p "$packages"
packages=$(cd -- "$packages" && pwd)
if [[ ! -f "$packages/Monta.Core.$version.nupkg" ]]; then
  dotnet pack "$root/src/Monta.Core/Monta.Core.csproj" -c Release -o "$packages" -p:Version="$version"
fi
mkdir "$temp/source"
cp "$packages/Monta.Core.$version.nupkg" "$temp/source/"
export NUGET_PACKAGES="$temp/cache"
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
dotnet restore "$temp/consumer/consumer.csproj" --source "$temp/source"
dotnet run --project "$temp/consumer/consumer.csproj" --no-restore
