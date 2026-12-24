namespace DriverScout.Core;

public sealed class Labels(string? language)
{
    public bool English { get; } = language == "en";
    public string T(string ru, string en) => English ? en : ru;

    public string State(DeviceState state) => state switch
    {
        DeviceState.MissingDriver => T("Без драйвера", "Missing driver"),
        DeviceState.Problem => T("Ошибка", "Problem"),
        DeviceState.Disabled => T("Отключено", "Disabled"),
        DeviceState.Healthy => T("Исправно", "Healthy"),
        _ => T("Статус неизвестен", "Status unavailable")
    };

    public string Problem(DeviceStatus status) => status.Disappeared == true
        ? T("Устройство исчезло при сканировании", "Device disappeared during the scan")
        : status.ProblemCode switch
        {
            1 => T("Устройство неправильно настроено", "Device is incorrectly configured"),
            10 => T("Запуск устройства невозможен", "Device cannot start"),
            18 => T("Требуется переустановка драйвера", "Reinstall the driver"),
            19 => T("Ошибка конфигурации", "Configuration error"),
            22 => T("Устройство отключено", "Device is disabled"),
            28 => T("Драйвер не установлен", "Driver is not installed"),
            31 => T("Windows не может загрузить драйверы", "Windows cannot load the required drivers"),
            32 => T("Служба драйвера отключена", "Driver service is disabled"),
            37 => T("Ошибка инициализации драйвера", "Driver initialization failed"),
            39 => T("Ошибка загрузки драйвера", "Driver could not be loaded"),
            43 => T("Устройство сообщило об ошибке", "Device reported a problem"),
            52 => T("Ошибка проверки цифровой подписи", "Digital signature verification failed"),
            uint code => T($"Ошибка устройства Windows {code}", $"Windows device problem {code}"),
            _ => State(status.State)
        };

    public string? DiagnosticHint(Device device)
    {
        const string descriptorFailure = @"USB\DEVICE_DESCRIPTOR_FAILURE";
        if (device.HardwareIds.Concat(device.CompatibleIds).Any(id =>
            id.Equals(descriptorFailure, StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(descriptorFailure + "&", StringComparison.OrdinalIgnoreCase)))
        {
            return T("Windows не смогла прочитать дескриптор USB-устройства. По этому ID нельзя определить модель. Проверьте другой USB-порт, кабель и питание, затем переподключите устройство.",
                "Windows could not read the USB device descriptor. This ID cannot identify the model. Try another USB port, check the cable and power, then reconnect the device.");
        }

        return device.Status.ProblemCode switch
        {
            10 => T("Проверьте подключение и наличие подходящего драйвера.",
                "Check the connection and look for a compatible driver."),
            22 => T("Если устройство нужно, включите его в диспетчере устройств.",
                "If you need the device, enable it in Device Manager."),
            28 => T("Поищите драйвер у производителя устройства или в Microsoft Update Catalog.",
                "Look for a driver from the device manufacturer or Microsoft Update Catalog."),
            43 => T("Причина может быть связана с устройством, подключением, прошивкой или драйвером.",
                "Possible causes include hardware, connection, firmware or driver issues."),
            52 => T("Поищите совместимый подписанный драйвер у производителя или в Microsoft Update Catalog.",
                "Look for a compatible signed driver from the manufacturer or Microsoft Update Catalog."),
            _ => null
        };
    }

    public string Filter(DeviceFilter filter) => filter switch
    {
        DeviceFilter.Actionable => T("Проблемные, кроме отключённых", "Problems excluding disabled"),
        DeviceFilter.MissingDriver => State(DeviceState.MissingDriver),
        DeviceFilter.AllProblems => T("Все проблемные", "All problem devices"),
        DeviceFilter.Disabled => T("Отключённые", "Disabled devices"),
        DeviceFilter.Unknown => T("Статус недоступен", "Status unavailable"),
        _ => T("Все устройства", "All devices")
    };

    public string Kind(IdKind kind) => kind switch
    {
        IdKind.Full => T("Полный ID", "Full ID"),
        IdKind.WithoutRevision => T("Без ревизии", "Without revision"),
        IdKind.VendorDevice => T("Производитель и устройство", "Vendor and device"),
        IdKind.Compatible => "Compatible ID",
        IdKind.Model => T("Модель из базы", "Database model"),
        IdKind.Computer => T("Модель компьютера", "Computer model"),
        _ => T("Название устройства", "Device name")
    };

    public string Support(SupportSite site)
    {
        var scope = site.Scope == SupportScope.Computer ? T("Производитель ПК", "Computer OEM") : T("Производитель компонента", "Component vendor");
        var kind = site.Kind switch
        {
            SupportPageKind.DriverCatalog => T("Каталог драйверов", "Driver catalog"),
            SupportPageKind.Contact => T("Контакты", "Contact"),
            _ => T("Поддержка", "Support")
        };
        return $"{kind} · {site.Name} ({scope})";
    }

    public string Provider(SearchProvider provider) => provider.Category switch
    {
        ProviderCategory.Official => provider.Name + T(" · официальный", " · official"),
        ProviderCategory.ThirdParty => (English && provider.Key == "yandex" ? "Yandex" : provider.Name)
            + T(" · сторонний", " · third-party"),
        _ => English && provider.Key == "yandex" ? "Yandex" : provider.Name
    };

    public string Advice => T("Сверяйте совместимость и подпись. Предпочитайте производителя или Microsoft Update Catalog.",
        "Check compatibility and signatures. Prefer the manufacturer or Microsoft Update Catalog.");
}
