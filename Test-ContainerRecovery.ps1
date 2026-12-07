param([string]$Project = 'flower-delivery')

$ErrorActionPreference = 'Stop'
$port = $env:SERVER_PORT ?? '5000'
$url = "http://127.0.0.1:$port"

function Compose {
    docker compose -p $Project @args
    if ($LASTEXITCODE) { throw "docker compose $args failed ($LASTEXITCODE)" }
}

function WaitForDatabase {
    foreach ($attempt in 1..30) {
        try {
            return Invoke-RestMethod "$url/api/orders" -TimeoutSec 5
        } catch {
            Start-Sleep -Seconds 1
        }
    }
    throw 'API did not recover'
}

$payload = @{
    operation = 'CreateOrder'
    data = @{
        customerName = "Recovery $([guid]::NewGuid())"
        phone = '123'
        bouquetName = 'Roses'
        flowers = 'Roses'
        price = 10
    }
} | ConvertTo-Json
$order = (Invoke-RestMethod "$url/api/flowers" -Method Post -ContentType 'application/json' -Body $payload).data
if (!$order.id) { throw 'Order was not created' }

Compose logs --tail 10
try {
    Compose stop postgres
    $response = Invoke-WebRequest "$url/api/db/status" -SkipHttpErrorCheck -TimeoutSec 15
    if ($response.StatusCode -ne 503) { throw "Expected HTTP 503, got $($response.StatusCode)" }
    $status = Invoke-RestMethod "$url/api/replication/status" -TimeoutSec 15
    if ($status.primary.state -ne 'UNAVAILABLE' -or $status.replica.state -ne 'UNAVAILABLE') {
        throw 'Expected both databases to be unavailable'
    }
    Write-Output 'PostgreSQL stopped: HTTP 503'
    Compose logs --tail 10
} finally {
    Compose up -d --wait postgres
}

$orders = WaitForDatabase
if ($order.id -notin $orders.id) { throw 'Order lost after PostgreSQL restart' }
$status = Invoke-RestMethod "$url/api/replication/status"
if ($status.primary.state -ne 'AVAILABLE' -or $status.replica.state -ne 'AVAILABLE') {
    throw 'Expected both databases to recover without restarting the server'
}

Compose up -d --force-recreate postgres server
$orders = WaitForDatabase
if ($order.id -notin $orders.id) { throw 'Order lost after container recreation' }
Compose ps
Compose logs --tail 10
Write-Output "Order $($order.id) survived PostgreSQL restart and container recreation"
