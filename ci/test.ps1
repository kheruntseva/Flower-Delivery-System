$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$db = 'flower-ci-' + [guid]::NewGuid().ToString('N')
$env:POSTGRES_PASSWORD = [guid]::NewGuid().ToString('N')
$server = $null
$results = New-Item TestResults -ItemType Directory -Force
Remove-Item TestResults/flowers.trx,TestResults/server.log,TestResults/server-error.log -ErrorAction SilentlyContinue

try {
    docker run -d --name $db -p '127.0.0.1::5432' -e POSTGRES_PASSWORD -e POSTGRES_DB=flower_delivery postgres:16
    if ($LASTEXITCODE) { throw 'PostgreSQL container failed to start' }
    $dbPort = (docker port $db 5432/tcp) -replace '^.*:', ''
    if ($LASTEXITCODE) { throw 'Cannot find PostgreSQL port' }
    $env:ConnectionStrings__Postgres = "Host=127.0.0.1;Port=$dbPort;Username=postgres;Password=$env:POSTGRES_PASSWORD;Database=flower_delivery"
    $deadline = (Get-Date).AddSeconds(60)
    do {
        docker exec $db pg_isready -h 127.0.0.1 -U postgres -d flower_delivery | Out-Null
        if (!$LASTEXITCODE) { break }
        if ((Get-Date) -ge $deadline) { throw 'PostgreSQL is not ready' }
        Start-Sleep 1
    } while ($true)

    $server = Start-Process dotnet -ArgumentList 'FlowerDelivery.Server/bin/Release/net9.0/FlowerDelivery.Server.dll --urls http://127.0.0.1:0' -PassThru -WindowStyle Hidden -RedirectStandardOutput "$results/server.log" -RedirectStandardError "$results/server-error.log"
    $deadline = (Get-Date).AddSeconds(60)
    do {
        $address = Select-String 'Now listening on: (http://127\.0\.0\.1:\d+)' "$results/server.log" | Select-Object -First 1
        if ($address) { break }
        if ($server.HasExited -or (Get-Date) -ge $deadline) {
            Get-Content "$results/server.log","$results/server-error.log"
            throw 'Test server is not ready'
        }
        Start-Sleep 1
    } while ($true)

    $env:SERVER_URL = $address.Matches[0].Groups[1].Value
    dotnet test FlowerDelivery.Tests/FlowerDelivery.Tests.csproj -c Release --no-build --results-directory TestResults --logger 'trx;LogFileName=flowers.trx' --logger 'console;verbosity=normal'
    if ($LASTEXITCODE) { throw 'Automated tests failed' }
}
finally {
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id }
    docker rm -f -v $db | Out-Null
}
