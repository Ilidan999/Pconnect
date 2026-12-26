using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pconnect;

// ---------- локализация ----------
static class Lang
{
    static readonly Dictionary<string, (string ru, string en)> Dict = new()
    {
        ["about_app"] = ("Управление VPN-клиентами в Windows. Pconnect следит за состоянием адаптера и помогает восстановить службы после отключения.", "Manage VPN clients on Windows. Pconnect monitors the adapter and helps restore services after disconnection."),
        ["updates"] = ("Обновления", "Updates"),
        ["updates_help"] = ("Проверить наличие новой версии на GitHub.", "Check GitHub for a newer release."),
        ["no_updates_repo"] = ("В файле конфигурации не указан репозиторий обновлений.", "The update repository is missing from the configuration file."),
        ["tray_help"] = ("Действует при автоматическом запуске с Windows.", "Applies when starting automatically with Windows."),
        ["autostart_unknown"] = ("Не удалось проверить автозапуск Windows.", "Could not check Windows startup."),
        ["rollback_failed"] = ("Не удалось отменить часть изменений. Проверьте параметры повторно.", "Some changes could not be reverted. Review your settings again."),
        ["profiles"] = ("Профили VPN", "VPN profiles"),
        ["main_profile"] = ("Основной профиль", "Default profile"),
        ["next_profile"] = ("При следующем подключении", "Next connection"),
        ["manage_profiles"] = ("Управление профилями", "Manage profiles"),
        ["active_profile"] = ("Активный профиль", "Active profile"),
        ["general_tab"] = ("Общие", "General"),
        ["compatibility"] = ("Совместимость", "Compatibility"),
        ["automation"] = ("Автоматизация", "Automation"),
        ["appearance"] = ("Оформление", "Appearance"),
        ["diagnostics"] = ("Диагностика", "Diagnostics"),
        ["about"] = ("О программе", "About"),
        ["compact"] = ("Компактный режим", "Compact mode"),
        ["expand"] = ("Полный режим", "Full view"),
        ["compact_help"] = ("Уменьшает окно и скрывает показатели сети.", "Use a smaller window without network measurements."),
        ["animations"] = ("Анимация подключения", "Connection animations"),
        ["accent"] = ("Цвет акцента", "Accent color"),
        ["violet"] = ("Фиолетовый", "Violet"),
        ["blue"] = ("Синий", "Blue"),
        ["rose"] = ("Розовый", "Rose"),
        ["connect_short"] = ("Подключить", "Connect"),
        ["disconnect_short"] = ("Отключить", "Disconnect"),
        ["cancel_short"] = ("Отменить", "Cancel"),
        ["setup_short"] = ("Настроить", "Set up"),
        ["restore_short"] = ("Восстановить", "Restore"),
        ["show_ip"] = ("Показать IP", "Show IP"),
        ["hide_ip"] = ("Скрыть IP", "Hide IP"),
        ["copy_ip"] = ("Скопировать IP", "Copy IP"),
        ["public_ip"] = ("Внешний IP", "Public IP"),
        ["hide_address"] = ("Скрывать IP на экране", "Hide IP on screen"),
        ["auto_ip"] = ("Проверять IP автоматически", "Check public IP automatically"),
        ["auto_ip_help"] = ("При запуске и смене подключения. Адрес определяет ipify, страну и город — IPinfo.", "On startup and connection changes. Uses ipify for the address and IPinfo for location."),
        ["network"] = ("Сеть", "Network"),
        ["download"] = ("Приём", "Download"),
        ["upload"] = ("Отдача", "Upload"),
        ["ping"] = ("Пинг", "Ping"),
        ["ping_help"] = ("До api.ipify.org при проверке IP. Прочерк означает, что ответа нет.", "To api.ipify.org during an IP check. A dash means no reply."),
        ["ms"] = ("мс", "ms"),
        ["mbps"] = ("Мбит/с", "Mbps"),
        ["kbps"] = ("Кбит/с", "Kbps"),
        ["startup"] = ("Запуск", "Startup"),
        ["session"] = ("Подключение", "Connection"),
        ["default_profile"] = ("Основной", "Default"),
        ["make_default"] = ("Сделать основным", "Set as default"),
        ["new"] = ("Создать", "New"),
        ["duplicate"] = ("Дублировать профиль", "Duplicate profile"),
        ["copy_suffix"] = ("копия", "copy"),
        ["delete"] = ("Удалить профиль", "Delete profile"),
        ["delete_confirm"] = ("Удалить профиль «{0}»?", "Delete profile “{0}”?"),
        ["no_profiles"] = ("Создайте первый профиль или импортируйте настройки из файла.", "Create your first profile or import profiles from a file."),
        ["apply_next"] = ("Изменения профиля применятся при следующем подключении.", "Profile changes apply to the next connection."),
        ["transfer"] = ("Перенос профилей", "Transfer profiles"),
        ["transfer_help"] = ("Экспорт включает команды и пути. Импорт заменит профили после сохранения и перенесёт только названия, адаптеры и стандартные команды Happ.", "Export includes commands and paths. Import replaces profiles on save and only brings over names, adapters and standard Happ commands."),
        ["export_error"] = ("Не удалось экспортировать файл.", "Could not export the file."),
        ["profile_limit"] = ("Можно сохранить до 100 профилей.", "You can save up to 100 profiles."),
        ["compat_help"] = ("При подключении Pconnect остановит выбранные службы и процессы, а после отключения восстановит их. Введите имена через запятую.", "Pconnect stops matching services and processes when connecting and restores them on disconnect. Separate names with commas."),
        ["service_list"] = ("Службы Windows", "Windows services"),
        ["process_list"] = ("Процессы без расширения .exe", "Processes without the .exe extension"),
        ["keyword_list"] = ("Совпадения в названиях служб и процессов", "Keywords in service and process names"),
        ["routing_option"] = ("Исправлять маршрутизацию IPv4", "Fix IPv4 routing"),
        ["drop_control"] = ("Предлагать переподключение при обрыве", "Offer to reconnect after a drop"),
        ["drop_help"] = ("Доступ в интернет при обрыве сохраняется.", "Internet access stays available after a drop."),
        ["browser_help"] = ("Перед перезапуском открытых браузеров появится запрос.", "Asks before restarting open browsers."),
        ["autostart_failed"] = ("Не удалось изменить задание автозапуска Windows.", "Could not update the Windows startup task."),
        ["discard_title"] = ("Сохранить изменения?", "Save your changes?"),
        ["discard_help"] = ("Изменились настройки или профили VPN.", "Your settings or VPN profiles have changed."),
        ["discard"] = ("Не сохранять", "Discard"),
        ["back"] = ("Вернуться", "Go back"),
        ["cancel_edits"] = ("Отмена", "Cancel"),
        ["changes"] = ("Есть изменения", "Unsaved changes"),
        ["saving"] = ("Сохранение…", "Saving…"),
        ["adapter_short"] = ("VPN-адаптер", "VPN adapter"),
        ["status"] = ("Состояние", "Status"),
        ["version"] = ("Версия", "Version"),
        ["check_updates"] = ("Проверить обновления", "Check for updates"),
        ["checking_updates"] = ("Проверяем обновления…", "Checking for updates…"),
        ["up_to_date"] = ("Установлена последняя версия.", "You're up to date."),
        ["check_failed"] = ("Не удалось проверить обновления.", "Could not check for updates."),
        ["view_release"] = ("Открыть страницу релиза", "View release page"),
        ["log_empty"] = ("В журнале пока нет записей.", "No log entries yet."),
        ["copy_failed"] = ("Буфер обмена недоступен.", "Clipboard unavailable."),
        ["keywords"] = ("Ключевые слова для служб и процессов", "Service and process keywords"),
        ["use_defaults"] = ("Использовать встроенные ключевые слова", "Use built-in keywords"),
        ["release_page"] = ("Открыть страницу релиза?", "Open the release page?"),
        ["update_error"] = ("Не удалось проверить или запустить установщик.", "Could not verify or start the installer."),
        ["retry_restore"] = ("Восстановить службы и процессы", "Restore services and processes"),
        ["restore_failed"] = ("Не удалось восстановить все службы и процессы. Подробности в журнале.", "Could not restore all services and processes. See the log."),
        ["restore_pending"] = ("Остались остановленные службы или процессы. Восстановите их перед подключением.", "Restore pending services or processes before connecting."),
        ["restoring"] = ("Восстановление программ…", "Restoring programs…"),
        ["prepare_failed"] = ("Не удалось подготовить службы и процессы. Подробности в журнале.", "Could not prepare services and processes. Check the log."),
        ["cancel_connect"] = ("Отменить подключение", "Cancel connection"),
        ["cancelling"] = ("Отмена подключения…", "Cancelling connection…"),
        ["connect_cancelled"] = ("Подключение отменено.", "Connection cancelled."),
        ["adapter_unavailable"] = ("Не удалось проверить адаптер. Проверка повторится автоматически.", "Could not read adapter status. Retrying automatically."),
        ["vpn_dropped"] = ("VPN-соединение прервано.", "VPN connection lost."),
        ["reconnect_confirm"] = ("Соединение прервано. Подключиться снова?", "Connection lost. Reconnect?"),
        ["reopen_client"] = ("Адаптер активен, но VPN-клиент закрыт. Открыть его снова?", "The adapter is active but the VPN client closed. Reopen it?"),
        ["profile_label"] = ("Профиль", "Profile"),
        ["checking_ip"] = ("Проверяем внешний IP…", "Checking public IP…"),
        ["ip_changed"] = ("Внешний IP изменился", "Public IP changed"),
        ["ip_unchanged"] = ("Внешний IP остался прежним", "Public IP is unchanged"),
        ["ip_no_baseline"] = ("Исходный IP неизвестен, сравнение недоступно", "Previous IP unknown, comparison unavailable"),
        ["ip_failed"] = ("Не удалось узнать внешний IP. Повторите проверку.", "Public IP unavailable. Try again."),
        ["routing"] = ("Настраиваем маршрутизацию…", "Configuring routing…"),
        ["routing_failed"] = ("Не удалось настроить маршрутизацию. Проверьте подключение.", "Could not configure routing. Check your connection."),
        ["dns_failed"] = ("Не удалось очистить кэш DNS.", "Could not flush the DNS cache."),
        ["busy_update"] = ("Дождитесь завершения операции с VPN.", "Wait for the VPN operation to finish."),
        ["subtitle"] = ("Универсальный помощник VPN", "Universal VPN helper"),
        ["disconnected"] = ("Не подключено", "Disconnected"),
        ["connected"] = ("VPN-адаптер активен", "VPN adapter is active"),
        ["connect"] = ("Включить VPN", "Connect VPN"),
        ["disconnect"] = ("Выключить VPN", "Disconnect VPN"),
        ["hint"] = ("После подключения просто откройте любой браузер", "After connecting, just open any browser"),
        ["open_vpn"] = ("Открыть VPN", "Open VPN"),
        ["check_ip"] = ("Проверить IP", "Check IP"),
        ["log"] = ("Журнал", "Log"),
        ["open_app"] = ("Открыть Pconnect", "Open Pconnect"),
        ["settings"] = ("Настройки", "Settings"),
        ["exit"] = ("Выход", "Exit"),
        ["disconnect_on_exit"] = ("Отключить VPN и восстановить программы перед выходом? Если выбрать «Нет», VPN останется включённым. Восстановление можно будет завершить в Pconnect после отключения VPN.", "Disconnect VPN and restore programs before exiting? Choose No to keep the VPN running and finish recovery in Pconnect after disconnecting."),
        ["connected_toast"] = ("VPN-адаптер активен", "VPN adapter is active"),
        ["disconnected_toast"] = ("VPN выключен", "VPN disconnected"),
        ["update_available"] = ("Доступна новая версия", "New version available"),
        ["your_ip"] = ("Ваш IP", "Your IP"),
        ["minimize"] = ("Свернуть", "Minimize"),
        ["close"] = ("Закрыть", "Close"),
        ["log_toggle"] = ("Журнал", "Log"),
        ["connecting"] = ("Подключение…", "Connecting…"),
        ["disconnecting"] = ("Отключение…", "Disconnecting…"),
        ["language"] = ("Язык", "Language"),
        ["add"] = ("＋ Добавить", "＋ Add"),
        ["sec_profile"] = ("ПРОФИЛЬ", "PROFILE"),
        ["sec_connection"] = ("ПОДКЛЮЧЕНИЕ", "CONNECTION"),
        ["sec_extra"] = ("ДОПОЛНИТЕЛЬНО", "ADDITIONAL"),
        ["name"] = ("Название", "Name"),
        ["connect_cmd"] = ("Команда подключения", "Connect command"),
        ["disconnect_cmd"] = ("Команда отключения", "Disconnect command"),
        ["adapter"] = ("Адаптер (для статуса)", "Adapter (for status)"),
        ["detect"] = ("Подобрать", "Detect"),
        ["client_path"] = ("Путь к приложению", "Application path"),
        ["fix_routing"] = ("Исправлять маршрутизацию (IgnoreDefaultRoutes)", "Fix routing (IgnoreDefaultRoutes)"),
        ["services"] = ("Службы для отключения (через запятую)", "Services to disable (comma-separated)"),
        ["processes"] = ("Процессы для завершения (через запятую)", "Processes to stop (comma-separated)"),
        ["kill_switch"] = ("Контроль обрыва — предложить переподключение, не блокирует интернет", "Drop detection — offer to reconnect, does not block internet"),
        ["offer_browser_restart"] = ("Предлагать перезапуск браузеров", "Offer to restart browsers"),
        ["confirm_browser_restart"] = ("Перезапустить открытые браузеры? Несохранённые данные могут потеряться.", "Restart open browsers? Unsaved work may be lost."),
        ["browse_client"] = ("Выбрать EXE", "Browse for EXE"),
        ["check_profile"] = ("Проверить профиль", "Check profile"),
        ["new_profile"] = ("Новый профиль", "New profile"),
        ["missing_actions"] = ("В настройках профиля укажите команды подключения и отключения.", "Set both connect and disconnect actions in the profile settings."),
        ["invalid_client_path"] = ("Файл VPN-клиента не найден. Выберите его заново.", "VPN application not found. Browse for it again."),
        ["missing_adapter"] = ("Адаптер не указан: Pconnect не сможет проверить статус VPN.", "No adapter selected: Pconnect cannot check VPN status."),
        ["adapter_check_hint"] = ("Адаптер не найден. Запустите VPN-клиент и проверьте имя адаптера.", "Adapter not found. Start your VPN client and check the adapter name."),
        ["profile_check_ok"] = ("Поля заполнены, адаптер найден. Подключение не запускалось.", "Required fields are set and the adapter was found. No connection was attempted."),
        ["invalid_profile_name"] = ("Укажите уникальное название длиной от 1 до 80 символов.", "Enter a unique profile name with 1 to 80 characters."),
        ["save_failed"] = ("Не удалось сохранить настройки.", "Could not save settings."),
        ["confirm_safe_import"] = ("Заменить профили в черновике? Останутся только названия, адаптеры и стандартные команды Happ. На диске список изменится после сохранения.", "Replace draft profiles? Only names, adapters and standard Happ commands will be imported. The file changes when you save."),
        ["first_profile_hint"] = ("Создайте или импортируйте профиль в настройках.", "Create or import a profile in Settings."),
        ["profile_required"] = ("Нужен профиль VPN", "VPN profile required"),
        ["set_up_profile"] = ("Настроить профиль", "Set up profile"),
        ["connect_timeout"] = ("Адаптер не активировался. Проверьте запуск VPN-клиента и имя адаптера в настройках.", "The adapter did not become active. Check that the VPN client starts and the adapter name is correct."),
        ["launch_failed"] = ("Не удалось запустить VPN. Проверьте установку клиента и команду профиля.", "Could not start the VPN. Check the client installation and profile command."),
        ["status_unknown"] = ("Статус VPN неизвестен", "VPN status unknown"),
        ["connect_error"] = ("Ошибка подключения. Подробности в журнале; проверьте профиль.", "Could not connect. See the log and check the profile."),
        ["disconnect_timeout"] = ("Не удалось подтвердить отключение. Проверьте VPN-клиент.", "Could not confirm disconnection. Check your VPN client."),
        ["manual_disconnect"] = ("Команда отключения недоступна. Отключите VPN в его приложении.", "No disconnect command is available. Disconnect in the VPN client."),
        ["tunnel_unverified"] = ("Не удалось подтвердить активность VPN-адаптера.", "Could not confirm that the VPN adapter is active."),
        ["save"] = ("Сохранить", "Save"),
        ["cancel"] = ("Закрыть", "Close"),
        ["saved"] = ("Настройки сохранены.", "Settings saved."),
        ["no_profile_save"] = ("Нет профиля для сохранения.", "No profile to save."),
        ["adapter_not_found"] = ("VPN-адаптер не найден. Подключите VPN и повторите.", "VPN adapter not found. Connect VPN and retry."),
        ["sec_data"] = ("ДАННЫЕ", "DATA"),
        ["export"] = ("Экспорт", "Export"),
        ["import"] = ("Импорт", "Import"),
        ["exported"] = ("Настройки экспортированы.", "Settings exported."),
        ["imported"] = ("Настройки импортированы.", "Settings imported."),
        ["import_error"] = ("Не удалось импортировать файл настроек.", "Failed to import the settings file."),
        ["client_not_found"] = ("VPN-клиент не найден.", "VPN client not found."),
        ["yes"] = ("Да", "Yes"),
        ["no"] = ("Нет", "No"),
        ["sound"] = ("Звук", "Sound"),
        ["autostart"] = ("Автозапуск с Windows", "Start with Windows"),
        ["start_in_tray"] = ("Сворачивать в трей при запуске", "Start minimized to tray"),
        ["clear_log"] = ("Очистить", "Clear"),
        ["copy_log"] = ("Копировать", "Copy"),
        ["select_all"] = ("Выделить всё", "Select all"),
        ["copied"] = ("Скопировано в буфер обмена", "Copied to clipboard"),
        ["general"] = ("ОБЩИЕ", "GENERAL"),
        ["update_now"] = ("Обновить сейчас?", "Update now?"),
        ["downloading_update"] = ("Скачивание обновления...", "Downloading update..."),
        ["update_download_failed"] = ("Не удалось скачать обновление.", "Failed to download the update."),
    };

    public static bool English => Prefs.Get("Lang");

    public static string T(string key) => T(key, English);

    public static string T(string key, bool english) =>
        Dict.TryGetValue(key, out var pair) ? (english ? pair.en : pair.ru) : key;

    public static void Apply(System.Windows.ResourceDictionary resources, bool english)
    {
        foreach (var (key, pair) in Dict)
            resources["L_" + key] = english ? pair.en : pair.ru;
    }
}

// ---------- автообновление ----------
static class UpdateChecker
{
    class ReleaseInfo
    {
        public string tag_name { get; set; }
        public string html_url { get; set; }
        public List<Asset> assets { get; set; }
    }

    class Asset
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
    }

    public static async Task<(string version, string downloadUrl, string releaseUrl, bool checkedOk)> CheckAsync(string repo, string currentVersion)
    {
        if (string.IsNullOrWhiteSpace(repo)) return default;
        try
        {
            using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            hc.DefaultRequestHeaders.UserAgent.ParseAdd("Pconnect");
            var json = await hc.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest");
            var rel = JsonSerializer.Deserialize<ReleaseInfo>(json);
            if (rel == null || string.IsNullOrEmpty(rel.tag_name)) return default;
            if (!IsNewer(rel.tag_name, currentVersion)) return (null, null, null, true);

            // ссылка на установщик среди файлов релиза (fallback — страница релиза)
            var installer = rel.assets?.FirstOrDefault(a =>
                a.name != null && a.name.StartsWith("Pconnect-Setup-") && a.name.EndsWith(".exe"));
            return (rel.tag_name, installer?.browser_download_url, rel.html_url, true);
        }
        catch { return default; }
    }

    static bool IsNewer(string tag, string current)
    {
        var a = Parse(tag);
        var b = Parse(current);
        for (int i = 0; i < 3; i++)
        {
            if (a[i] > b[i]) return true;
            if (a[i] < b[i]) return false;
        }
        return false;
    }

    static int[] Parse(string v)
    {
        var parts = (v ?? "").Trim().TrimStart('v', 'V').Split('.');
        var r = new int[3];
        for (int i = 0; i < 3; i++)
            r[i] = i < parts.Length && int.TryParse(parts[i], out var n) ? n : 0;
        return r;
    }
}
