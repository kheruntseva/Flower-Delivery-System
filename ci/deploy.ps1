param([Parameter(Mandatory)][string]$Image)

$ErrorActionPreference = 'Stop'
$namespace = 'flower-lab10'

function Kube {
    $input | kubectl --context docker-desktop -n $namespace @args
    if ($LASTEXITCODE) { throw "kubectl failed: $args" }
}

$ns = Kube create namespace $namespace --dry-run=client -o yaml
$ns | Kube apply -f -
$secret = Kube get secret flower-delivery-db --ignore-not-found -o name
if (!$secret) {
    $password = [guid]::NewGuid().ToString('N')
    $connection = "Host=postgres;Username=postgres;Password=$password;Database=flower_delivery;Timeout=3"
    Kube create secret generic flower-delivery-db "--from-literal=POSTGRES_PASSWORD=$password" "--from-literal=ConnectionStrings__Postgres=$connection"
}

Kube apply -f configmap.yaml -f postgres.yaml -f service.yaml
Kube rollout status statefulset/flower-delivery-postgres --timeout=180s
$deployment = Kube set image --local -f deployment.yaml "server=$Image" -o yaml
$deployment | Kube apply -f -
Kube rollout status deployment/flower-delivery-server --timeout=180s
Kube get deployment,pods,service -o wide
$deployed = Kube get deployment flower-delivery-server -o 'jsonpath={.spec.template.spec.containers[0].image}'
if ($deployed -ne $Image) { throw "Unexpected deployed image: $deployed" }
Write-Output "Deployed image: $deployed"

New-Item TestResults -ItemType Directory -Force | Out-Null
$forward = Start-Process kubectl -ArgumentList "--context docker-desktop -n $namespace port-forward svc/flower-delivery-server :8080 --address 127.0.0.1" -PassThru -WindowStyle Hidden -RedirectStandardOutput TestResults/forward.log -RedirectStandardError TestResults/forward-error.log
try {
    $deadline = (Get-Date).AddSeconds(20)
    do {
        $address = Select-String 'Forwarding from (127\.0\.0\.1:\d+)' TestResults/forward.log | Select-Object -First 1
        if ($address) { break }
        if ($forward.HasExited -or (Get-Date) -ge $deadline) {
            Get-Content TestResults/forward-error.log
            throw 'Service port-forward failed'
        }
        Start-Sleep 1
    } while ($true)

    $env:SERVER_URL = 'http://' + $address.Matches[0].Groups[1].Value
    Invoke-RestMethod $env:SERVER_URL -TimeoutSec 10
    dotnet FlowerDelivery.Client/bin/Release/net9.0/FlowerDelivery.Client.dll --order-demo
    if ($LASTEXITCODE) { throw 'Order operations through Service failed' }
}
finally {
    if (!$forward.HasExited) { Stop-Process -Id $forward.Id }
    Kube logs deployment/flower-delivery-server --tail=40
}
