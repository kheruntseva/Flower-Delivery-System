# Лабораторная работа № 9. Развертывание в Kubernetes

**Вариант 14 — заказ и доставка цветов.** Клиент C# обращается к ASP.NET Core по HTTP. Все экземпляры сервера используют PostgreSQL через `postgres:5432`. База хранит данные на PVC. Журнал Pub/Sub и учебное состояние консенсуса живут в памяти каждого Pod.

## Запуск

Из корня проекта в PowerShell. Для новой базы задать `$env:POSTGRES_PASSWORD = [guid]::NewGuid().ToString('N')`. Если том уже создан, использовать пароль этой базы. Для проверки до Kubernetes запустить `docker compose up -d --wait` и открыть клиент с `SERVER_URL=http://localhost:5000`. Для отдельного локального кластера выполнить `minikube start --driver=docker --profile=flower-lab9`.

```powershell
kubectl config current-context
kubectl cluster-info
kubectl get nodes
docker build -t flower-delivery-server:lab9 .
```

В Docker Desktop с одноузловым Kubernetes используется локальный образ. Для Minikube выполнить `minikube -p flower-lab9 image load flower-delivery-server:lab9`.

```powershell
kubectl create namespace flower-lab9
kubectl -n flower-lab9 create secret generic flower-delivery-db "--from-literal=POSTGRES_PASSWORD=$env:POSTGRES_PASSWORD" "--from-literal=ConnectionStrings__Postgres=Host=postgres;Port=5432;Username=postgres;Password=$env:POSTGRES_PASSWORD;Database=flower_delivery;Timeout=3"
kubectl -n flower-lab9 apply -f postgres.yaml -f configmap.yaml -f service.yaml
kubectl -n flower-lab9 rollout status statefulset/flower-delivery-postgres --timeout=180s
kubectl -n flower-lab9 apply -f deployment.yaml
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server --timeout=120s
kubectl -n flower-lab9 get deployments,pods,services,pvc -o wide
kubectl -n flower-lab9 logs deployment/flower-delivery-server
kubectl -n flower-lab9 port-forward service/flower-delivery-server 18080:8080
```

Во втором терминале:

```powershell
$env:SERVER_URL = 'http://127.0.0.1:18080'
dotnet run --project FlowerDelivery.Client
dotnet test FlowerDelivery.Tests --filter FullyQualifiedName~IntegrationTests
```

Пункт 29 клиента создаёт заказ, изменяет букет и оформляет доставку. Интеграционный тест `Order_CanBeCreatedCustomizedAndScheduled` проверяет те же три операции. Селектор Service `app: flower-delivery-server` совпадает с меткой Pod, а оба порта Service равны 8080. В журнале запуска проверить строку `APP_MODE=kubernetes`.

## Масштабирование и отказ

```powershell
kubectl -n flower-lab9 scale deployment/flower-delivery-server --replicas=3
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
kubectl -n flower-lab9 scale deployment/flower-delivery-server --replicas=2
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
kubectl -n flower-lab9 scale deployment/flower-delivery-server --replicas=3
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
$pod = kubectl -n flower-lab9 get pod -l app=flower-delivery-server --field-selector=status.phase=Running -o jsonpath='{.items[0].metadata.name}'
kubectl -n flower-lab9 delete pod $pod --wait=false
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
```

Сравнить имена Pod до и после удаления. Перезапустить `port-forward`, если его сеанс завершился при удалении Pod, и повторить запрос `Invoke-RestMethod "$env:SERVER_URL/api/orders"`.

Deployment задаёт желаемое число экземпляров через `replicas`. ReplicaSet создаёт замену при удалении Pod. Пока новый Pod запускается и проходит проверку готовности, число доступных экземпляров может быть меньше заданного. Три серверных Pod используют один PostgreSQL, поэтому его доступность и пропускная способность влияют на весь сервис.

## Диагностика

```powershell
kubectl -n flower-lab9 set image deployment/flower-delivery-server server=flower-delivery-server:missing
kubectl -n flower-lab9 get pods -l app=flower-delivery-server
kubectl -n flower-lab9 get events --sort-by=.metadata.creationTimestamp
kubectl -n flower-lab9 set image deployment/flower-delivery-server server=flower-delivery-server:lab9
kubectl -n flower-lab9 rollout status deployment/flower-delivery-server
kubectl -n flower-lab9 logs deployment/flower-delivery-server
```

У нового Pod с отсутствующим тегом ожидается `ErrImagePull` или `ImagePullBackOff`. В событиях и `kubectl describe pod <имя>` виден запрошенный тег. После применения манифеста повторить интеграционные тесты через Service.

## Docker и Kubernetes

| Параметр | Docker Compose | Kubernetes |
|---|---|---|
| Конфигурация | `compose.yaml` | Deployment, Service, ConfigMap и Secret |
| Запуск | `docker compose up` | `kubectl apply` |
| Экземпляры | Контейнеры сервисов | Pod, управляемые Deployment |
| Доступ | Опубликованные порты | ClusterIP и локальный port-forward |
| Масштабирование | `docker compose up --scale` | `kubectl scale` |
| Восстановление | Перезапуск по политике контейнера | Контроллер создаёт Pod взамен удалённого |
| Диагностика | `docker compose ps`, `logs` | `kubectl get`, `describe`, `logs`, события |
| Среда | Docker Engine | Кластер Kubernetes |

## Фактические результаты

До развертывания сервер запущен локально с PostgreSQL 16 в Docker. Все 68 существующих тестов прошли, включая проверки создания заказа, изменения букета, оформления доставки и обработки невалидного запроса. В журнале локального запуска зафиксировано `APP_MODE=default`.

Сборка через исходный Dockerfile завершилась после повторных попыток доступа к MCR и NuGet. Для развертывания использован уже имевшийся образ ЛР №8 (`06cb2ac5c2a0`). Обновлённые сборки `FlowerDelivery.*.dll` получены через `dotnet publish FlowerDelivery.Server -c Release` и скопированы в `/app/` поверх исходного образа. Полученный `flower-delivery-server:lab9` запустился, ответил на HTTP-запрос и вывел `APP_MODE=container`. Консольный клиент выполнил три операции из пункта 29, каждая вернула `SUCCESS`. При прогоне с сервером в Docker и отдельной тестовой базой также прошли все 68 тестов.

Проверка Kubernetes выполнена в Docker Desktop через контекст `docker-desktop`. Один узел `docker-desktop` с Kubernetes v1.32.2 был в состоянии `Ready`. В пространстве имён `flower-lab9` запустились Deployment `flower-delivery-server` с образом `flower-delivery-server:lab9` и PostgreSQL 16. PVC размером 1 ГиБ получил состояние `Bound`.

Service `flower-delivery-server` получил ClusterIP `10.110.191.75`. Селектор `app=flower-delivery-server` выбрал Pod с этой меткой, порт и targetPort равны 8080. Через `kubectl port-forward` клиент создал заказ, изменил букет и оформил доставку. Все три операции вернули `SUCCESS`, и сервер записал их в журнал. После масштабирования EndpointSlice показал три адреса сервера.

| Эксперимент | Задано | Фактически | Наблюдение |
|---|---:|---:|---|
| Первоначальный запуск | 1 | 1 | Pod `64786455c7-tcq4t` готов |
| Масштабирование вверх | 3 | 3 | Все Pod готовы, тест трёх операций прошёл |
| Масштабирование вниз | 2 | 2 | Третий Pod завершался |
| Повторное масштабирование вверх | 3 | 3 | Все Pod готовы |
| Удаление `64786455c7-tcq4t` | 3 | 2 готовы | Удаляемый Pod в `Terminating`, замена в `ContainerCreating` |
| Восстановление | 3 | 3 | Новый Pod `64786455c7-qxpc9` готов, API вернул ранее сохранённые заказы |

ConfigMap `flower-delivery-config` передал ключ `APP_MODE` в одноимённую переменную окружения. После запуска все три сервера записали `APP_MODE=kubernetes`.

При установке тега `flower-delivery-server:missing` новый Pod получил `ErrImagePull`, а в событиях были видны неверный тег и `ImagePullBackOff`. Три готовых экземпляра продолжали работать. После возврата тега `lab9` Deployment снова показал `3/3`. Все 8 интеграционных тестов прошли через Service при начальном развертывании, после замены Pod и после исправления тега.
