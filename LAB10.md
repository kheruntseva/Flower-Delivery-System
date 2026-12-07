# ЛР №10. CI/CD для Flower Delivery

Вариант 14 — заказ и доставка цветов. Консольный клиент на C# обращается к API ASP.NET Core по HTTP. Сервер выполняет операции с заказами и хранит их в PostgreSQL. В решении также находятся общие модели, компоненты Pub/Sub и консенсуса, демонстрация с семафором и проект xUnit. В Kubernetes клиент подключается к API через Service, а PostgreSQL хранит данные на PVC.

| Параметр | Значение |
|---|---|
| Репозиторий | [Flower-Delivery-System](https://github.com/kheruntseva/Flower-Delivery-System/tree/lab10), ветка `lab10` |
| Задание Jenkins | `Flower-Delivery-CI-CD`, тип Pipeline |
| Путь к сценарию | `Jenkinsfile` в корне |
| Среда | Windows, .NET SDK 9.0.200, Git 2.56.0.windows.4, Docker 28.3.3, kubectl 1.32.2 |
| Kubernetes | Docker Desktop, контекст `docker-desktop`, пространство имён `flower-lab10` |
| Локальная проверка | 1 проект xUnit, 68 тестов, 68 пройдено, 0 ошибок |
| Локальный Jenkins | [Jenkins 2.580.2](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/), Java 21 |

## Git и Jenkins

В конфигурации задания открой **Pipeline → Pipeline script from SCM → Git**. URL — `https://github.com/kheruntseva/Flower-Delivery-System.git`, ветка — `*/lab10`, Script Path — `Jenkinsfile`. Запуски выполняются вручную через **Build Now**. Дополнительно можно настроить Poll SCM, чтобы Jenkins проверял репозиторий по расписанию.

В Git хранятся исходники, тесты, `FlowerDelivery.sln`, Dockerfile, манифесты Kubernetes и сценарии CI/CD. Коммит связывает исходный код с журналом сборки и тегом образа. Сервер находится в `FlowerDelivery.Server`, тесты — в `FlowerDelivery.Tests`, клиент — в `FlowerDelivery.Client`. На Windows-исполнителе Jenkins должны быть доступны Git, .NET 9 SDK, Docker и kubectl, а также контекст Docker Desktop.

На компьютере, где настроена лабораторная, имя пользователя Jenkins — `lab10`. Пароль хранится вне репозитория в файле `%LOCALAPPDATA%\FlowerDeliveryLab10\admin-password.txt`. Если Jenkins остановлен, запусти `Start-Jenkins.ps1` из той же папки. При первом запуске задания Git не получил значение `GIT_CONFIG_VALUE_0` из окружения процесса. При запуске Jenkins скрипт убирает унаследованные переменные временной конфигурации Git.

| Этап | Что показать в Jenkins |
|---|---|
| Checkout | Клонирование из настроенного Git SCM и строку с SHA коммита |
| Restore | `dotnet restore FlowerDelivery.sln` и результат восстановления NuGet |
| Build | Сборку всего решения в Release |
| Test | Результаты xUnit и архив `TestResults/flowers.trx`. `IntegrationTests` проверяет HTTP API и БД, `LoadTests` — последовательные и параллельные запросы. Остальные классы проверяют бизнес-логику, Pub/Sub, консенсус и работу с PostgreSQL |
| Package | Сборку по Dockerfile из ЛР №8 и вывод `docker image inspect`. Тег имеет вид `номер-сборки-короткий-SHA` |
| Deploy | Новый образ в Deployment, результат `rollout status`, состояние Pod, ответ Service, три операции клиента и журнал сервера |

Тестовый сервер и временная PostgreSQL запускаются на свободных локальных портах. После тестов процессы и временный контейнер удаляются. В целевой среде используется PostgreSQL из манифеста `postgres.yaml`, пароль создаётся в Kubernetes Secret. Docker Desktop с runtime `docker://` использует общие локальные образы Docker и одноузлового кластера. В Deployment стоит `imagePullPolicy: IfNotPresent`. Для отдельного кластера понадобится загрузка образа на узлы или доступный им реестр.

## Запуски для показа

| Запуск | Что открыть в Console Output |
|---|---|
| [№1](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/1/console) | Первый запуск. Ошибка окружения Git, устранена в скрипте запуска Jenkins |
| [№2](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/2/console) | 68 успешных тестов и ошибка получения SHA в Package. Исправление читает SHA командой `git rev-parse` |
| [№3](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/3/console) | Намеренно ошибочный Assert, 67 тестов прошли, один упал. Package и Deploy пропущены |
| [№4](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/4/console) | Все этапы успешны. Образ `flower-delivery-server:4-4e970fff4307` собран по корневому Dockerfile, проверен через `docker image inspect` и развёрнут через Deployment `flower-delivery-server`, контейнер `server` |
| [№5](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/5/console) | Эксперимент с неверным именем контейнера в Deploy |
| [№6](http://127.0.0.1:9090/job/Flower-Delivery-CI-CD/6/console) | Восстановление конфигурации и обновление ответа API до `Flower delivery server is running (Lab 10)` |

## Показ на защите

1. Покажи структуру репозитория, решение, настройки SCM задания, Jenkinsfile и Dockerfile. Jenkins исполняет этапы Pipeline и сохраняет их статус и Console Output.
2. Открой успешный запуск. В Console Output сопоставь коммит Checkout, 68 тестов, тег образа и строку `successfully rolled out`. Dockerfile публикует сервер через .NET SDK и запускает его от пользователя `app` в образе ASP.NET Runtime.
3. Покажи ошибочный запуск. В `FlowerShopServiceTests.cs` для `BookingRejectsNonPositiveQuantity` ожидаемый код `400` временно заменяется на `401`. После коммита и push нажми **Build Now**. `dotnet test` возвращает ненулевой код, поэтому `Test` получает статус ошибки, а `Package` и `Deploy` пропускаются. Восстанови проверку через `git revert <SHA ошибочного коммита>`, отправь изменение и повтори запуск.
4. Покажи ошибку Deploy. В `ci/deploy.ps1` временно замени `"server=$Image"` на `"missing-server=$Image"`. Тесты проходят, образ собирается, но `kubectl set image` сообщает, что такого контейнера в манифесте нет. После эксперимента верни правильное имя.
5. Для показа обновления исходников измени текст ответа `GET /` в `FlowerDelivery.Server/Program.cs`, сохранив фразу `Flower delivery server is running`, проверяемую интеграционным тестом. После push и **Build Now** сравни SHA, тег, Pod и ответ API с предыдущим запуском.
6. Покажи клиент и журнал командами ниже. Клиент создаёт заказ, меняет состав букета и оформляет доставку. В интерактивном меню тот же сценарий запускает пункт 29.

```powershell
kubectl -n flower-lab10 get 'deployments,pods,services' -o wide
kubectl -n flower-lab10 rollout status deployment/flower-delivery-server
kubectl -n flower-lab10 port-forward svc/flower-delivery-server 18080:8080
```

Во втором терминале из корня проекта:

```powershell
$env:SERVER_URL = 'http://127.0.0.1:18080'
Invoke-RestMethod $env:SERVER_URL
dotnet run --project FlowerDelivery.Client -- --order-demo
kubectl -n flower-lab10 logs deployment/flower-delivery-server --tail=40
```

Локальная проверка выполняется командами `dotnet restore FlowerDelivery.sln`, `dotnet build FlowerDelivery.sln -c Release --no-restore` и `powershell -NoProfile -File ci/test.ps1`.

## Что объяснить

- **Continuous Integration** проверяет изменения при интеграции в общую ветку. **Continuous Delivery** автоматически готовит проверенный артефакт к развёртыванию, которое может требовать подтверждения. **Continuous Deployment** развёртывает проверенный образ автоматически после прохождения этапов.
- При ручном развёртывании разработчик запускает сборку, тесты, упаковку и обновление Kubernetes отдельными командами. Jenkins связывает их с одним коммитом, проверяет коды завершения и сохраняет журнал. При сбое тестов Kubernetes продолжает использовать предыдущий образ.
- `kubectl rollout status` ждёт готовности новой версии Deployment. Затем клиент проверяет фактическую доступность API и операции через Service. Агенту нужен доступ к Docker и Kubernetes, а одноузловый кластер и локальное хранилище образов ограничивают переносимость этой конфигурации.
