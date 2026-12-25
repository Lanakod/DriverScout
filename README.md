![DriverScout](assets/banner.svg)

# DriverScout

Портативная утилита Windows для поиска драйверов по аппаратным идентификаторам.

[Русский](README.md) | [English](README.en.md)

[![CI](https://github.com/Lanakod/DriverScout/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/Lanakod/DriverScout/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/Lanakod/DriverScout)](https://github.com/Lanakod/DriverScout/releases)
[![Total downloads](https://img.shields.io/github/downloads/Lanakod/DriverScout/total)](https://github.com/Lanakod/DriverScout/releases)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10%20LTS-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![C# 14](https://img.shields.io/badge/C%23-14-68217A)](https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-14)
[![Windows](https://img.shields.io/badge/Platform-Windows-0078D4)](#системные-требования)
[![x64](https://img.shields.io/badge/Architecture-x64-blue)](#системные-требования)
[![Portable](https://img.shields.io/badge/Portable-Yes-success)](https://github.com/Lanakod/DriverScout/releases)
[![MIT + NO CLAUDE](https://img.shields.io/badge/License-MIT%20%2B%20NO%20CLAUDE-red)](LICENSE)
[![No telemetry](https://img.shields.io/badge/Telemetry-None-success)](SECURITY.md)

**[Скачать последнюю версию](https://github.com/Lanakod/DriverScout/releases/latest)**

## О проекте

DriverScout помогает специалистам поддержки найти подходящий драйвер для проблемного устройства. Состояние берётся из диспетчера устройств Windows. Поисковые ссылки открываются в системном браузере.

## Интерфейс

В меню дополнительных действий откройте **Присутствие устройств**. Режим **Отсутствующие** показывает сохранённые Windows записи. Отключённое через Диспетчер устройств оборудование может по-прежнему присутствовать. Для отсутствующих устройств поиск и фильтры работают и в таблице, и в дереве.

После уведомления PnP проверьте снимок клавишей F5. Автосканирование включается отдельно на текущий сеанс. Журнал сеанса доступен в том же меню. [Охват, актуальность и ограничения](docs/PRESENCE.md)

**0.1.7 · Hardware Topology & Performance** готовится к выпуску. Версию опубликованных сборок смотрите в Releases.

На панели над списком переключайте таблицу и дерево (Ctrl+T), меняйте присутствие (Ctrl+Shift+P), открывайте локальный журнал (Ctrl+J). F5 обновляет локальные данные. В отчёте эта клавиша возвращает к локальному компьютеру. Источник и актуальность подписаны текстом. Автосканирование включается только по вашему выбору. [Замеры производительности](docs/PERFORMANCE.md).

Для дерева выберите **Устройства по подключению** (Ctrl+T). Фильтр и поиск сохраняют цепочку родителей. Кнопка **↑ Родитель** (Alt+↑) поднимает на один уровень. Для полной картины выберите все устройства. Пути подключения и свойства шины доступны в расширенных сведениях. [Ограничения и приватность](docs/TOPOLOGY.md)

В 0.1.5 откройте сведения об устройстве для проверки статуса Windows и совпадения ID. История установки читается по запросу. Можно разобрать несколько ID офлайн, проверить адрес поиска и выбрать поля карточки поддержки. Сортировка доступна в заголовках таблицы. Для сеанса без записи настроек запустите GUI с `--no-save-settings`.

[Windows](docs/DIAGNOSTICS.md) · [CLI](docs/CLI.md) · [Performance](docs/PERFORMANCE.md)

<details><summary>Примеры на тестовых данных</summary>

![diagnostics](assets/screenshot-diagnostics.png)

![setupapi](assets/screenshot-setupapi.png)

![decoder](assets/screenshot-decoder.png)

![preview](assets/screenshot-preview.png)

![card](assets/screenshot-card.png)

</details>

![Офлайн-определение PCI-устройства и поиск драйвера в светлой теме](assets/screenshot-light.png)

![Подсказка при ошибке USB-дескриптора в тёмной теме на тестовом устройстве](assets/screenshot-dark.png)

![Окно «О программе» со сведениями о разработчике и сборке](assets/screenshot-about.png)

![Импортированный отчёт и поиск для удалённого компьютера](assets/screenshot-remote.png)

![Сравнение двух диагностических снимков](assets/screenshot-comparison.png)

## Возможности

- Автоматическое сканирование подключённых устройств, отдельная категория Code 28 и фильтры по проблемам.
- Hardware IDs, Compatible IDs, состояние, код ошибки и сведения об установленном драйвере.
- Поиск по полному или сокращённому PCI, USB, HDAUDIO и HID ID, выбранному Compatible ID, модели из базы или модели компьютера. Название устройства из Windows отображается отдельно.
- Встроенные базы PCI и USB определяют производителя, устройство и точное совпадение PCI subsystem офлайн. Совпадение служит ориентиром при поиске модели. Ссылки поддержки компонента и компьютера показаны отдельно, если известны.
- Карточки статистики переключают фильтры. В одном блоке можно выбрать аппаратный или совместимый ID, скопировать его и открыть поисковый сервис.
- Локальные подсказки для распространённых кодов и ошибок USB-дескриптора предлагают, что проверить. [Коды диспетчера устройств](https://support.microsoft.com/en-us/windows/hardware/drivers/error-codes-in-device-manager-in-windows).
- Импорт отчётов, сравнение снимков и очередь ручного поиска для нескольких устройств.
- Ручной поиск по нескольким ID, копирование и экспорт. Русский и английский интерфейс, системная, светлая и тёмная темы.

## Сценарии использования

- После переустановки Windows найти драйвер сетевой карты и перенести HTML-отчёт на компьютер с интернетом.
- Проверить ошибки диспетчера устройств, включая отключённые устройства, отдельным фильтром.
- Вставить аппаратные ID удалённого компьютера в ручной поиск.

## Системные требования

Целевые платформы — Windows 10 и 11 x64. Проверка запуска и сканирования выполнена на Windows 11 x64, сборка 26300. Для Lite требуется [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0). Portable включает среду выполнения. Приложение запускается с обычными правами и использует системную отрисовку WinForms.

## Скачать

Сверьте SHA256SUMS.txt и три файла CycloneDX (*.cdx.json). После публикации тега проверьте происхождение сборок через GitHub CLI. [Инструкция](docs/VERIFICATION.md)

    gh attestation verify DriverScout-x64.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-x64-Lite.exe --repo Lanakod/DriverScout
    gh attestation verify DriverScout-cli-x64.exe --repo Lanakod/DriverScout

Файлы [последнего опубликованного релиза](https://github.com/Lanakod/DriverScout/releases/latest):

- **DriverScout-x64.exe** — автономный Portable.
- **DriverScout-x64-Lite.exe** — компактная сборка со штатной .NET Desktop Runtime.
- **DriverScout-cli-x64.exe** — автономная консольная диагностика.
- **SHA256SUMS.txt** — контрольные суммы. Сравните их с результатом `Get-FileHash -Algorithm SHA256 .\DriverScout*.exe`.

## Дерево из JSON

    .\\DriverScout-cli-x64.exe topology --input report.json --depth 3
    .\\DriverScout-cli-x64.exe topology --input report.json --device "#2" --format json

Номера узлов действуют только внутри одного снимка. При чтении файла команда использует данные отчёта. [Параметры CLI](docs/CLI.md) · [Примечания к версии](docs/RELEASE-0.1.7.md).

## Быстрый старт

1. Запустите EXE и дождитесь сканирования.
2. Выберите устройство, идентификатор и поисковый сервис.
3. После установки драйвера через выбранный официальный источник нажмите F5.

Ctrl+F переводит фокус на поиск, Ctrl+C копирует выбранный ID, Ctrl+S открывает экспорт. Режим `--manual` запускает ручной поиск без начального сканирования. Настройки хранятся в необязательном `driverscout.json` рядом с приложением.

## Поисковые сервисы

Google, Яндекс, DuckDuckGo, Bing, Driver.ru (сторонний каталог) и Microsoft Update Catalog (официальный источник). В ручном поиске можно выбрать целевую версию Windows и архитектуру или не указывать любой из параметров. Microsoft Update Catalog и Driver.ru получают исходный ID. Свои провайдеры добавляются в настройках через HTTPS-шаблон с `{id}`. Сверяйте совместимость и цифровую подпись. Предпочитайте производителя или Microsoft Update Catalog.

## Работа без интернета

Сканирование, фильтры, конфигурация, подготовка ссылок и экспорт работают офлайн. Для открытия поисковой страницы нужен интернет.

## Удалённая диагностика

На целевом компьютере выгрузите все устройства в JSON. Скопируйте файл на компьютер администратора и откройте его через Ctrl+O или перетащите в окно DriverScout. Команда `DriverScout-x64.exe --open report.json` открывает файл при запуске без первичного сканирования. Для поиска используются сведения из отчёта. Отчёт отражает состояние на момент сканирования.

После повторного локального сканирования выберите «Сравнить» в меню дополнительных действий. Для пары файлов используйте «Сравнить два отчёта». Device Instance ID помогает сопоставить строки. Совпадения в импортированных отчётах остаются неопределёнными. В этом же меню доступны группировка, выбор нескольких устройств и массовые действия с копированием ссылок, HTML-отчётом по выборке и очередью ручного поиска.

## Автоматизация

    .\DriverScout-cli-x64.exe scan --all --format json --output before.json
    .\DriverScout-cli-x64.exe scan --all --format json --output after.json
    .\DriverScout-cli-x64.exe compare --before before.json --after after.json
    .\DriverScout-cli-x64.exe scan --missing --format json --fail-on-missing
    $missingDriver = $LASTEXITCODE -eq 6

[Справочник CLI](docs/CLI.md) · [Совместимость JSON](docs/REPORTS.md)

## Экспорт

TXT, CSV, JSON (схема 3) и самодостаточный HTML включают сведения о сканировании и идентификации. Можно выгрузить устройства без драйвера, требующие внимания (по умолчанию), все проблемы, текущий фильтр или все устройства. HTML группирует ссылки по запросу и выделяет официальные источники. Device Instance ID добавляется отдельной опцией.

## Безопасность и приватность

Сканирование читает локальные данные. Пользователь сам открывает ссылки и устанавливает драйверы. Телеметрия и фоновые сетевые запросы отсутствуют. Подробнее в [политике безопасности](SECURITY.md).

## Сборка

Установите .NET SDK 10.0.405 на Windows. В PowerShell выполните:

    ./scripts/build.ps1
    ./scripts/test.ps1
    ./scripts/publish.ps1

EXE и SHA256 появятся в `artifacts/win-x64/`.

## Структура

- [DriverScout.App](src/DriverScout.App) — WinForms.
- [DriverScout.Windows](src/DriverScout.Windows) — чтение Windows PnP.
- [DriverScout.Cli](src/DriverScout.Cli) — CLI.
- [DriverScout.Core](src/DriverScout.Core) — идентификаторы, ссылки, настройки и отчёты.
- [Тесты](tests/DriverScout.Tests), [скрипты](scripts) и [GitHub Actions](.github/workflows).

## Ошибки

Используйте [формы GitHub Issues](https://github.com/Lanakod/DriverScout/issues/new/choose). Перед публикацией удалите уникальные идентификаторы, серийные номера и персональные данные.

## Участие

См. [инструкции для участников](CONTRIBUTING.md) и [правила общения](CODE_OF_CONDUCT.md).

## Разработчик

Максим Малахов (Lanakod), DevOps / NetOps. [Сайт](https://lanakod.com) · [GitHub](https://github.com/Lanakod).

## Лицензия

Source Available. [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE). Встроенные базы PCI и USB распространяются по BSD-3-Clause. [Уведомления о сторонних компонентах](THIRD_PARTY_NOTICES.md) и лицензии Portable доступны через «О программе». [Условия .NET для Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md).
