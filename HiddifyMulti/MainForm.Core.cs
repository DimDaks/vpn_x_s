// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 4 из 6 (Полный файл)
// ==============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public partial class MainForm : Form
    {
        private readonly string _appDir;
        private readonly string _configIni;
        private readonly string _routesIni;
        private readonly string _commentsIni;
        private readonly string _instanceName;
        private readonly string _workBaseDir;

        private string _xrayPath = "";
        private string _singBoxPath = "";
        private string _pingTestUrlsStr = "";
        private int _pingTimeoutMs = 8000;
        private int _pingMaxWorkers = 4;
        private string _testSpecStr = "0";
        private string _speedTestUrl = "";
        private int _speedTestTimeoutSec = 20;
        private string _dnsRemoteUrl = "";
        private string _geoCheckUrl = "";

        private bool _bypassRu = false;
        private bool _sysProxyMode = false;
        private bool _tunMode = false;
        private bool _autoFailover = false;
        private bool _showHoverTip = false;

        // Настройки нормализации транспортов (управляются из multi_config.ini)
        private readonly TransportNormalizationOptions _transportOpts = new();

        // Авто-ротация выделенных серверов
        private int _autoRotateIntervalSec = 10;
        private CancellationTokenSource? _autoRotateCts;
        private bool _isAutoRotating = false;

        // Фоновый мониторинг (Живой пульс)
        private bool _bgMonEnabled = false;
        private int _bgMonBatchSize = 5;
        private int _bgMonIntervalSec = 60;
        private int _bgMonTimeoutMs = 6000;
        private int _bgMonFilter = 1;
        private bool _bgMonNoDigits = true;
        private string _bgMonProfile = "<Неактивные>";
        private DateTime _bgMonNextRun = DateTime.MinValue;
        private bool _bgMonRunning = false;

        // Профили, маршруты, заметки и активные слоты
        private List<string> _profileList = new();
        private string _currentProfile = "Основной";
        private readonly Dictionary<string, ProfileCacheEntry> _profileCache = new();
        private List<ServerNode> _servers = new();
        private List<ServerNode> _visibleServers = new();
        private readonly Dictionary<int, RunningSlotInfo> _runningSlots = new();
        private readonly Dictionary<int, string> _serverGeoCache = new();
        private readonly Dictionary<string, string> _domainRoutes = new();
        private readonly Dictionary<string, string> _serverComments = new();

        private int _nextUniqueId = 1;
        private int _sortCol = 1;
        private bool _sortAsc = true;
        private bool _suppressProfileEvent = false;

        // Состояние тестера и отложенной очереди
        private bool _isTesting = false;
        private string _testMode = "ping";
        private CancellationTokenSource? _testCts;
        private readonly HashSet<int> _testingUids = new();
        private PendingBatchJob? _pendingBatchTest;
        private int _pingUrlRotateIdx = 0;
        private int _speedUrlRotateIdx = 0;
        private readonly ConcurrentDictionary<int, byte> _reservedTestPorts = new();

        // Auto-Failover
        private readonly Dictionary<int, int> _failoverStrikes = new();
        private bool _failoverChecking = false;

        // Элементы интерфейса (инициализируются в MainForm.UiAndDialogs.cs)
        private Button _btnImport = null!;
        private Button _btnActions = null!;
        private ComboBox _cmbProfile = null!;
        private Button _btnProfMenu = null!;
        private CheckBox _chkTun = null!;
        private CheckBox _chkSysProxy = null!;
        private TextBox _edtTestSpec = null!;
        private TextBox _edtSearch = null!;
        private Button _btnClearSearch = null!;
        private Label _lblStats = null!;
        private ListView _lv = null!;
        private Label _lblStatus = null!;
        private ToolTip _rowToolTip = null!;

        private System.Windows.Forms.Timer _bgTimer = null!;
        private System.Windows.Forms.Timer _failoverTimer = null!;

        public MainForm()
        {
            string exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? Application.ExecutablePath) ?? AppDomain.CurrentDomain.BaseDirectory;
            _appDir = exeDir.TrimEnd('\\');
            _configIni = Path.Combine(_appDir, "multi_config.ini");
            _routesIni = Path.Combine(_appDir, "routes.ini");
            _commentsIni = Path.Combine(_appDir, "comments.ini");

            _instanceName = Path.GetFileName(_appDir);
            if (string.IsNullOrEmpty(_instanceName)) _instanceName = "Root";

            string folderHash = SystemUtils.CalcCrc32(_appDir.ToLowerInvariant());
            _workBaseDir = Path.Combine(Path.GetTempPath(), $"HiddifyMulti_{_instanceName}_{folderHash}");
            Directory.CreateDirectory(_workBaseDir);

            IniHelper.EnsureUtf16Le(_configIni);
            LoadConfigAndPaths();
            InitProfiles();
            CoreProcessRunner.KillOrphanedCores(_workBaseDir);

            InitializeUi();
            PreloadAllProfiles();
            LoadDomainRoutes();
            LoadServerComments();
            RestoreWindowAndColumns();
            ApplyCurrentSort(false);
            RefreshListView();

            Shown += async (_, _) => await RestoreAllProfilesActiveServersAsync();

            _bgTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _bgTimer.Tick += async (_, _) => await BgMonitorTickAsync();
            _bgTimer.Start();

            _failoverTimer = new System.Windows.Forms.Timer { Interval = 20000 };
            _failoverTimer.Tick += async (_, _) => await FailoverCheckTickAsync();
            _failoverTimer.Start();
        }

        private bool ReadBoolIni(string section, string key, bool defaultVal)
        {
            string raw = IniHelper.Read(_configIni, section, key, "");
            if (string.IsNullOrEmpty(raw))
            {
                IniHelper.Write(_configIni, section, key, defaultVal ? "1" : "0");
                return defaultVal;
            }
            return raw.Trim() == "1";
        }

        private void LoadConfigAndPaths()
        {
            _xrayPath = IniHelper.Read(_configIni, "Main", "XrayPath", "");
            if (string.IsNullOrEmpty(_xrayPath) || !File.Exists(_xrayPath))
            {
                foreach (var p in new[] { @"C:\Core\Xray-windows-64\xray.exe", Path.Combine(_appDir, "xray.exe"), Path.Combine(_appDir, @"Xray-windows-64\xray.exe") })
                {
                    if (File.Exists(p)) { _xrayPath = p; break; }
                }
            }
            if (!string.IsNullOrEmpty(_xrayPath) && File.Exists(_xrayPath))
                IniHelper.Write(_configIni, "Main", "XrayPath", _xrayPath);

            _singBoxPath = IniHelper.Read(_configIni, "Main", "SingBoxPath", "");
            if (string.IsNullOrEmpty(_singBoxPath) || !File.Exists(_singBoxPath))
            {
                foreach (var p in new[] { @"C:\Core\sing-box\sing-box.exe", Path.Combine(_appDir, "sing-box.exe"), Path.Combine(_appDir, @"sing-box\sing-box.exe") })
                {
                    if (File.Exists(p)) { _singBoxPath = p; break; }
                }
            }
            if (!string.IsNullOrEmpty(_singBoxPath) && File.Exists(_singBoxPath))
                IniHelper.Write(_configIni, "Main", "SingBoxPath", _singBoxPath);

            if ((string.IsNullOrEmpty(_xrayPath) || !File.Exists(_xrayPath)) &&
                (string.IsNullOrEmpty(_singBoxPath) || !File.Exists(_singBoxPath)))
            {
                MessageBox.Show("Не найдены ядра xray.exe или sing-box.exe!\nУкажите пути в multi_config.ini (секция [Main], ключи XrayPath и SingBoxPath).",
                    "Ошибка запуска", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }

            _transportOpts.ReplaceRawWithTcp = ReadBoolIni("Transport", "ReplaceRawWithTcp", true);
            _transportOpts.ReplaceNoneWithTcp = ReadBoolIni("Transport", "ReplaceNoneWithTcp", true);
            _transportOpts.ReplaceSplitHttpWithXhttp = ReadBoolIni("Transport", "ReplaceSplitHttpWithXhttp", true);
            _transportOpts.ReplaceH2WithHttp = ReadBoolIni("Transport", "ReplaceH2WithHttp", true);
            _transportOpts.HiddifyCompatTls = ReadBoolIni("Transport", "HiddifyCompatTls", true);

            string rawRotateSec = IniHelper.Read(_configIni, "AutoRotate", "IntervalSec", "");
            if (!int.TryParse(rawRotateSec, out _autoRotateIntervalSec) || _autoRotateIntervalSec <= 0)
            {
                _autoRotateIntervalSec = 10;
                IniHelper.Write(_configIni, "AutoRotate", "IntervalSec", "10");
            }

            _pingTestUrlsStr = IniHelper.Read(_configIni, "Ping", "TestUrls", "");
            if (string.IsNullOrEmpty(_pingTestUrlsStr))
            {
                _pingTestUrlsStr = "http://cp.cloudflare.com/generate_204|http://www.gstatic.com/generate_204|https://www.google.com/generate_204";
                IniHelper.Write(_configIni, "Ping", "TestUrls", _pingTestUrlsStr);
            }

            _pingTimeoutMs = IniHelper.ReadInt(_configIni, "Ping", "TimeoutMs", 8000);
            if (_pingTimeoutMs <= 0) { _pingTimeoutMs = 8000; IniHelper.Write(_configIni, "Ping", "TimeoutMs", "8000"); }

            _pingMaxWorkers = IniHelper.ReadInt(_configIni, "Ping", "MaxWorkers", 4);
            if (_pingMaxWorkers <= 0) { _pingMaxWorkers = 4; IniHelper.Write(_configIni, "Ping", "MaxWorkers", "4"); }

            _testSpecStr = IniHelper.Read(_configIni, "Ping", "TestSpec", "0");
            if (string.IsNullOrEmpty(_testSpecStr)) _testSpecStr = "0";

            _speedTestUrl = IniHelper.Read(_configIni, "SpeedTest", "TestUrl", "");
            if (string.IsNullOrEmpty(_speedTestUrl))
            {
                _speedTestUrl = "https://cachefly.cachefly.net/10mb.test|https://ash-speed.hetzner.com/10MB.bin|https://speed.cloudflare.com/__down?bytes=25000000";
                IniHelper.Write(_configIni, "SpeedTest", "TestUrl", _speedTestUrl);
            }

            _speedTestTimeoutSec = IniHelper.ReadInt(_configIni, "SpeedTest", "TimeoutSec", 20);
            if (_speedTestTimeoutSec <= 0) { _speedTestTimeoutSec = 20; IniHelper.Write(_configIni, "SpeedTest", "TimeoutSec", "20"); }

            string watchdogUrls = IniHelper.Read(_configIni, "Watchdog", "StreamUrls", "");
            if (string.IsNullOrEmpty(watchdogUrls))
            {
                watchdogUrls = "CacheFly (100 МБ)=https://cachefly.cachefly.net/100mb.test|Hetzner Ashburn (10 ГБ)=https://ash-speed.hetzner.com/10GB.bin|OVH Proof (10 ГБ)=https://proof.ovh.net/files/10Gb.dat|Cloudflare (1 ГБ поток)=https://speed.cloudflare.com/__down?bytes=1073741824|Selectel (1 ГБ)=https://speedtest.selectel.ru/1GB|Яндекс Зеркало (ls-lR.gz)=https://mirror.yandex.ru/ubuntu/ls-lR.gz";
                IniHelper.Write(_configIni, "Watchdog", "StreamUrls", watchdogUrls);
            }

            _dnsRemoteUrl = IniHelper.Read(_configIni, "Main", "DnsRemoteUrl", "");
            if (string.IsNullOrEmpty(_dnsRemoteUrl))
            {
                _dnsRemoteUrl = "https://1.1.1.1/dns-query";
                IniHelper.Write(_configIni, "Main", "DnsRemoteUrl", _dnsRemoteUrl);
            }

            _geoCheckUrl = IniHelper.Read(_configIni, "Main", "GeoCheckUrl", "").Trim();
            _bypassRu = IniHelper.ReadInt(_configIni, "Main", "BypassRu", 0) == 1;
            _sysProxyMode = IniHelper.ReadInt(_configIni, "Main", "SysProxyMode", 0) == 1;
            _tunMode = IniHelper.ReadInt(_configIni, "Main", "TunMode", 0) == 1;
            _autoFailover = IniHelper.ReadInt(_configIni, "Main", "AutoFailover", 0) == 1;
            _showHoverTip = ReadBoolIni("Main", "ShowHoverTip", false);

            _sortCol = IniHelper.ReadInt(_configIni, "Main", "SortCol", 1);
            _sortAsc = IniHelper.ReadInt(_configIni, "Main", "SortAsc", 1) == 1;

            _bgMonEnabled = IniHelper.ReadInt(_configIni, "BgMonitor", "Enabled", 0) == 1;
            _bgMonBatchSize = IniHelper.ReadInt(_configIni, "BgMonitor", "BatchSize", 5);
            _bgMonIntervalSec = IniHelper.ReadInt(_configIni, "BgMonitor", "IntervalSec", 60);
            _bgMonTimeoutMs = IniHelper.ReadInt(_configIni, "BgMonitor", "TimeoutMs", 6000);
            _bgMonFilter = IniHelper.ReadInt(_configIni, "BgMonitor", "Filter", 1);
            _bgMonNoDigits = IniHelper.ReadInt(_configIni, "BgMonitor", "NoDigits", 1) == 1;
            _bgMonProfile = IniHelper.Read(_configIni, "BgMonitor", "TargetProfile", "<Неактивные>");

            if (_tunMode && !SystemUtils.IsAdministrator())
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" });
                    Environment.Exit(0);
                }
                catch
                {
                    _tunMode = false;
                    IniHelper.Write(_configIni, "Main", "TunMode", "0");
                }
            }
        }

        // ======================================================================
        // ИМПОРТ И ОБНОВЛЕНИЕ ПОДПИСОК ПО HTTP / HTTPS URL
        // ======================================================================
        private async Task OpenSubscriptionImportAsync()
        {
            string savedUrl = IniHelper.Read(_configIni, "Subscriptions", _currentProfile, "").Trim();
            int? activePort = _runningSlots.Values.FirstOrDefault()?.LocalPort;

            using var dlg = new SubscriptionImportForm(_currentProfile, _profileList, savedUrl, activePort);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            if (dlg.SaveUrlForProfile)
                IniHelper.Write(_configIni, "Subscriptions", dlg.TargetProfile, dlg.SubscriptionUrl);

            int? proxyPort = dlg.UseActiveProxy ? activePort : null;
            await DownloadAndApplySubscriptionAsync(dlg.SubscriptionUrl, dlg.TargetProfile, proxyPort, dlg.ReplaceExistingServers);
        }

        private async Task RefreshProfileSubscriptionAsync(string profileName)
        {
            string savedUrl = IniHelper.Read(_configIni, "Subscriptions", profileName, "").Trim();
            if (string.IsNullOrEmpty(savedUrl))
            {
                SetStatus($"Для профиля «{profileName}» не сохранён URL подписки.");
                return;
            }

            int? activePort = _runningSlots.Values.FirstOrDefault()?.LocalPort;
            await DownloadAndApplySubscriptionAsync(savedUrl, profileName, activePort, replaceOld: false);
        }

        private async Task DownloadAndApplySubscriptionAsync(string url, string targetProfile, int? socksProxyPort, bool replaceOld)
        {
            string viaNote = socksProxyPort.HasValue ? $" через прокси (порт {socksProxyPort.Value})" : " напрямую";
            SetStatus($"🌐 Загрузка подписки для «{targetProfile}»{viaNote}...");

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                string rawContent = await NativeNetworkTester.DownloadSubscriptionTextAsync(url, socksProxyPort, cts.Token);

                if (string.IsNullOrWhiteSpace(rawContent))
                {
                    SetStatus("Сервер подписки вернул пустой ответ.");
                    MessageBox.Show(this, "Сервер подписки вернул пустой ответ.", "Импорт подписки", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (!_profileCache.ContainsKey(targetProfile))
                    _profileCache[targetProfile] = new ProfileCacheEntry { Servers = LoadDatabaseFromFile(targetProfile) };

                if (replaceOld)
                {
                    var list = _profileCache[targetProfile].Servers;
                    var kept = list.Where(s => _runningSlots.ContainsKey(s.Uid)).ToList();
                    _profileCache[targetProfile].Servers = kept;
                    if (targetProfile == _currentProfile)
                        _servers = kept;
                }

                int added = AddLinksToDatabase(rawContent, targetProfile);
                if (targetProfile == _currentProfile)
                {
                    RenumberServers();
                    ApplyCurrentSort(false);
                    RefreshListView();
                }

                SetStatus(added > 0
                    ? $"🌐 Подписка «{targetProfile}»: добавлено новых серверов — {added} шт."
                    : $"🌐 Подписка «{targetProfile}»: новых серверов не найдено (все уже есть в базе).");
            }
            catch (Exception ex)
            {
                SetStatus($"Ошибка загрузки подписки: {ex.Message}");
                MessageBox.Show(this, $"Не удалось загрузить подписку:\n{ex.Message}", "Ошибка подписки", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ======================================================================
        // ПРОФИЛИ И БАЗЫ ДАННЫХ (servers_db_<Профиль>.txt)
        // ======================================================================
        private string SanitizeProfileName(string name)
        {
            string s = Regex.Replace(name.Trim(), @"[\\/:*?""<>|]+", "_").Replace("|", "_").Trim();
            return string.IsNullOrEmpty(s) ? "Основной" : s;
        }

        private string GetProfileDbPath(string profName) =>
            Path.Combine(_appDir, $"servers_db_{SanitizeProfileName(profName)}.txt");

        private void InitProfiles()
        {
            string rawList = IniHelper.Read(_configIni, "Profiles", "List", "");
            _profileList = rawList.Split('|', StringSplitOptions.RemoveEmptyEntries)
                                  .Select(SanitizeProfileName)
                                  .Distinct()
                                  .ToList();
            if (_profileList.Count == 0) _profileList.Add("Основной");

            string savedCur = SanitizeProfileName(IniHelper.Read(_configIni, "Profiles", "Current", "Основной"));
            if (!_profileList.Contains(savedCur)) _profileList.Insert(0, savedCur);

            foreach (var dbFile in Directory.GetFiles(_appDir, "servers_db_*.txt"))
            {
                string fn = Path.GetFileNameWithoutExtension(dbFile);
                if (fn.StartsWith("servers_db_"))
                {
                    string pName = SanitizeProfileName(fn.Substring("servers_db_".Length));
                    if (!string.IsNullOrEmpty(pName) && !_profileList.Contains(pName))
                        _profileList.Add(pName);
                }
            }

            _currentProfile = savedCur;
            string curDb = GetProfileDbPath(_currentProfile);
            string legacyDb = Path.Combine(_appDir, "servers_db.txt");
            if (!File.Exists(curDb) && File.Exists(legacyDb))
                try { File.Copy(legacyDb, curDb, true); } catch { }

            SaveProfilesToIni();
            IniHelper.Write(_configIni, "Profiles", "Current", _currentProfile);
        }

        private void SaveProfilesToIni()
        {
            IniHelper.DeleteKey(_configIni, "Profiles", "List");
            IniHelper.Write(_configIni, "Profiles", "List", string.Join("|", _profileList));
        }

        private void PreloadAllProfiles()
        {
            foreach (var p in _profileList)
            {
                var list = LoadDatabaseFromFile(p);
                _profileCache[p] = new ProfileCacheEntry { Servers = list };
            }
            _servers = _profileCache[_currentProfile].Servers;
        }

        private static string AppendTestHistory(string currentHist, string newVal, int maxItems = 5)
        {
            if (string.IsNullOrWhiteSpace(newVal) || newVal == "—" || newVal == "Прерван")
                return currentHist;

            var list = string.IsNullOrWhiteSpace(currentHist)
                ? new List<string>()
                : currentHist.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();

            list.Insert(0, newVal.Trim());
            if (list.Count > maxItems)
                list = list.Take(maxItems).ToList();

            return string.Join(";", list);
        }

        private List<ServerNode> LoadDatabaseFromFile(string profName)
        {
            string targetDb = GetProfileDbPath(profName);
            var list = new List<ServerNode>();
            if (!File.Exists(targetDb)) return list;

            byte[] rawBytes = File.ReadAllBytes(targetDb);
            string fileText;
            if (rawBytes.Length >= 2 && rawBytes[0] == 0xFF && rawBytes[1] == 0xFE)
                fileText = Encoding.Unicode.GetString(rawBytes, 2, rawBytes.Length - 2);
            else if (rawBytes.Length >= 2 && rawBytes[0] == 0xFE && rawBytes[1] == 0xFF)
                fileText = Encoding.BigEndianUnicode.GetString(rawBytes, 2, rawBytes.Length - 2);
            else if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
                fileText = Encoding.UTF8.GetString(rawBytes, 3, rawBytes.Length - 3);
            else
            {
                try
                {
                    fileText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(rawBytes);
                }
                catch
                {
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                    fileText = Encoding.GetEncoding(1251).GetString(rawBytes);
                }
            }

            foreach (var rawLine in fileText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string line = rawLine.Trim().TrimStart('\uFEFF');
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;

                var parts = line.Split('|');
                int lPort = 3080;
                string pingVal = "—", speedVal = "—", pingHist = "", speedHist = "", uri = "";
                int imgOk = -1;
                bool isAct = false, isFav = false;

                if (parts.Length >= 10 && int.TryParse(parts[0].Trim(), out _) && int.TryParse(parts[1].Trim(), out lPort) &&
                    (parts[4].Trim() is "0" or "1") && (parts[5].Trim() is "0" or "1") &&
                    int.TryParse(parts[8].Trim(), out imgOk))
                {
                    pingVal = parts[2].Trim();
                    speedVal = parts[3].Trim();
                    isAct = parts[4].Trim() == "1";
                    isFav = parts[5].Trim() == "1";
                    pingHist = parts[6].Trim();
                    speedHist = parts[7].Trim();
                    uri = ProxyUriParser.CleanUri(string.Join("|", parts.Skip(9)));
                }
                else if (parts.Length >= 7 && int.TryParse(parts[0].Trim(), out _) && int.TryParse(parts[1].Trim(), out lPort) &&
                    (parts[4].Trim() is "0" or "1") && (parts[5].Trim() is "0" or "1"))
                {
                    pingVal = parts[2].Trim();
                    speedVal = parts[3].Trim();
                    isAct = parts[4].Trim() == "1";
                    isFav = parts[5].Trim() == "1";
                    uri = ProxyUriParser.CleanUri(string.Join("|", parts.Skip(6)));
                }
                else if (parts.Length >= 6 && int.TryParse(parts[0].Trim(), out _) && int.TryParse(parts[1].Trim(), out lPort) &&
                         (parts[4].Trim() is "0" or "1"))
                {
                    pingVal = parts[2].Trim();
                    speedVal = parts[3].Trim();
                    isAct = parts[4].Trim() == "1";
                    uri = ProxyUriParser.CleanUri(string.Join("|", parts.Skip(5)));
                }
                else if (parts.Length >= 5 && int.TryParse(parts[0].Trim(), out _) && int.TryParse(parts[1].Trim(), out lPort))
                {
                    pingVal = parts[2].Trim();
                    isAct = parts[3].Trim() == "1";
                    uri = ProxyUriParser.CleanUri(string.Join("|", parts.Skip(4)));
                }
                else
                {
                    uri = ProxyUriParser.CleanUri(line);
                }

                if (string.IsNullOrEmpty(uri) || !Regex.IsMatch(uri, @"^(vless|vmess|trojan|ss|ssr|hy2|hysteria2|tuic|wireguard)://", RegexOptions.IgnoreCase))
                    continue;

                uri = ProxyUriParser.NormalizeAndAuditUri(uri);

                var sum = ProxyUriParser.ParseSummary(uri, _transportOpts);
                list.Add(new ServerNode
                {
                    Uid = _nextUniqueId++,
                    Profile = profName,
                    Id = list.Count + 1,
                    Uri = uri,
                    CanonKey = ProxyUriParser.GetCanonicalProxyKey(uri, _transportOpts),
                    Name = sum.name,
                    Type = sum.type,
                    Addr = sum.addr,
                    Port = sum.port,
                    Net = sum.net,
                    Insecure = sum.insecure,
                    LocalPort = lPort,
                    Ping = string.IsNullOrEmpty(pingVal) ? "—" : pingVal,
                    Speed = string.IsNullOrEmpty(speedVal) ? "—" : speedVal,
                    PingHistory = pingHist,
                    SpeedHistory = speedHist,
                    ImageOk = imgOk,
                    Active = isAct,
                    Fav = isFav
                });
            }

            return list;
        }

        private void SaveDatabase(string? profName = null)
        {
            profName ??= _currentProfile;
            var list = profName == _currentProfile
                ? _servers
                : (_profileCache.TryGetValue(profName, out var e) ? e.Servers : new List<ServerNode>());
            SaveDatabaseToFile(profName, list);
        }

        private void SaveDatabaseToFile(string profName, List<ServerNode> list)
        {
            string targetDb = GetProfileDbPath(profName);
            if (list.Count == 0 && File.Exists(targetDb))
            {
                try
                {
                    string existing = File.ReadAllText(targetDb);
                    if (existing.Contains("://")) return;
                }
                catch { }
            }
            var sb = new StringBuilder();
            sb.AppendLine("# HiddifyMulti Database v87 (ID | LocalPort | Ping | Speed | Active | Fav | PingHist | SpeedHist | ImgOk | URI)");
            foreach (var s in list)
            {
                sb.AppendLine($"{s.Id}|{s.LocalPort}|{s.Ping}|{s.Speed}|{(s.Active ? 1 : 0)}|{(s.Fav ? 1 : 0)}|{s.PingHistory}|{s.SpeedHistory}|{s.ImageOk}|{ProxyUriParser.CleanUri(s.Uri)}");
            }
            try
            {
                string tmp = targetDb + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                File.Move(tmp, targetDb, true);
            }
            catch (Exception ex)
            {
                SetStatus($"Ошибка сохранения базы [{profName}]: {ex.Message}");
            }
        }

        private void RenumberServers()
        {
            for (int i = 0; i < _servers.Count; i++)
                _servers[i].Id = i + 1;
        }

        // ======================================================================
        // АВТО-РОТАЦИЯ ВЫДЕЛЕННЫХ СЕРВЕРОВ (ПО ОЧЕРЕДИ ВНИЗ ПО СПИСКУ)
        // ======================================================================
        private async Task StartAutoRotateAsync(List<ServerNode> queue)
        {
            StopAutoRotate(silent: true);
            if (queue.Count == 0) return;

            int sec = IniHelper.ReadInt(_configIni, "AutoRotate", "IntervalSec", _autoRotateIntervalSec);
            if (sec > 0) _autoRotateIntervalSec = sec;

            _autoRotateCts = new CancellationTokenSource();
            var ct = _autoRotateCts.Token;
            _isAutoRotating = true;

            int sharedPort = queue[0].LocalPort;
            ServerNode? currentActive = null;

            try
            {
                for (int i = 0; i < queue.Count; i++)
                {
                    if (ct.IsCancellationRequested) break;
                    var srv = queue[i];

                    if (currentActive != null && currentActive.Uid != srv.Uid)
                    {
                        StopServerProxy(currentActive);
                        InvalidateServerRow(currentActive.Uid);
                    }

                    if (!_tunMode)
                    {
                        var conflict = _runningSlots.Values.FirstOrDefault(x => !x.IsTun && x.LocalPort == sharedPort && x.Server.Uid != srv.Uid);
                        if (conflict != null)
                        {
                            StopServerProxy(conflict.Server);
                            InvalidateServerRow(conflict.Server.Uid);
                        }
                    }
                    else
                    {
                        var existingTun = _runningSlots.Values.FirstOrDefault(x => x.IsTun && x.Server.Uid != srv.Uid);
                        if (existingTun != null)
                        {
                            StopServerProxy(existingTun.Server);
                            InvalidateServerRow(existingTun.Server.Uid);
                        }
                    }

                    srv.LocalPort = sharedPort;
                    int visIdx = FindVisibleRowByUid(srv.Uid);
                    bool started = await StartServerProxyAsync(srv, visIdx, silent: true);
                    InvalidateServerRow(srv.Uid);
                    UpdateStats();

                    if (started)
                    {
                        currentActive = srv;
                        if (visIdx >= 0 && visIdx < _lv.VirtualListSize)
                        {
                            _lv.EnsureVisible(visIdx);
                        }
                    }

                    if (i == queue.Count - 1)
                    {
                        SetStatus(started
                            ? $"🔄 Авто-ротация завершена [{i + 1}/{queue.Count}]: активен #{srv.Id} «{srv.Name}» (порт {sharedPort})"
                            : $"🔄 Авто-ротация завершена [{i + 1}/{queue.Count}]: #{srv.Id} не запустился.");
                        break;
                    }

                    for (int rem = _autoRotateIntervalSec; rem > 0; rem--)
                    {
                        if (ct.IsCancellationRequested) break;
                        string stateStr = started ? $"активен #{srv.Id} «{srv.Name}»" : $"ошибка старта #{srv.Id}";
                        SetStatus($"🔄 Ротация [{i + 1}/{queue.Count}]: {stateStr} | след. через {rem} сек (Esc — стоп)");
                        await Task.Delay(1000, ct);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                string activeNote = currentActive != null ? $" (оставлен #{currentActive.Id} «{currentActive.Name}»)" : "";
                SetStatus($"⏹ Авто-ротация остановлена по Esc{activeNote}.");
            }
            finally
            {
                _isAutoRotating = false;
                _autoRotateCts?.Dispose();
                _autoRotateCts = null;
            }
        }

        private void StopAutoRotate(bool silent = false)
        {
            if (_autoRotateCts != null)
            {
                try { _autoRotateCts.Cancel(); } catch { }
            }
            if (!silent && _isAutoRotating)
            {
                SetStatus("Остановка авто-ротации...");
            }
        }

        // ======================================================================
        // АСИНХРОННЫЙ ЗАПУСК / ОСТАНОВКА ПРОКСИ-СЕРВЕРОВ И ГИБРИДНЫХ МОСТОВ
        // ======================================================================
        private async Task<bool> StartServerProxyAsync(ServerNode srv, int rowIdx = -1, bool silent = false)
        {
            if (_runningSlots.ContainsKey(srv.Uid)) return true;

            string profName = string.IsNullOrEmpty(srv.Profile) ? _currentProfile : srv.Profile;
            int targetPort = srv.LocalPort;

            if (_tunMode)
            {
                var existingTun = _runningSlots.Values.FirstOrDefault(x => x.IsTun);
                if (existingTun != null)
                {
                    if (silent) return false;
                    var res = MessageBox.Show(
                        $"В режиме TUN может работать только один сервер одновременно!\nСейчас включён: [{existingTun.Profile}] #{existingTun.Server.Id} «{existingTun.Server.Name}»\n\nПереключить TUN на #{srv.Id} «{srv.Name}»?",
                        "Конфликт режима TUN", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (res != DialogResult.Yes) { InvalidateServerRow(srv.Uid); return false; }

                    StopServerProxy(existingTun.Server);
                    InvalidateServerRow(existingTun.Server.Uid);
                }
            }
            else
            {
                var conflict = _runningSlots.Values.FirstOrDefault(x => !x.IsTun && x.LocalPort == targetPort);
                if (conflict != null)
                {
                    if (silent) return false;
                    var res = MessageBox.Show(
                        $"Локальный порт {targetPort} уже занят сервером:\n[{conflict.Profile}] #{conflict.Server.Id} «{conflict.Server.Name}»\n\nОстановить его и запустить #{srv.Id} на порту {targetPort}?",
                        $"Конфликт порта {targetPort}", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (res != DialogResult.Yes) { InvalidateServerRow(srv.Uid); return false; }

                    StopServerProxy(conflict.Server);
                    InvalidateServerRow(conflict.Server.Uid);
                }

                var extProc = SystemUtils.GetPortOwnerProcess(targetPort);
                if (extProc != null)
                {
                    if (silent) return false;
                    var res = MessageBox.Show(
                        $"Порт {targetPort} в системе уже занят процессом:\n{extProc.Value.name} (PID: {extProc.Value.pid})\n\nЗавершить этот процесс и перехватить порт {targetPort}?",
                        "Конфликт порта в системе", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (res == DialogResult.Yes)
                    {
                        try { Process.GetProcessById(extProc.Value.pid).Kill(true); await Task.Delay(250); } catch { }
                    }
                    else { InvalidateServerRow(srv.Uid); return false; }
                }
            }

            var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts);
            if (p == null)
            {
                if (!silent) MessageBox.Show($"Не удалось разобрать ссылку для #{srv.Id}.", "Ошибка парсинга", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            string engine = CoreConfigBuilder.ChooseEngineForServer(p, _xrayPath, _singBoxPath, _tunMode);
            if (string.IsNullOrEmpty(engine))
            {
                if (!silent) MessageBox.Show("Не найдены исполняемые файлы xray.exe или sing-box.exe.", "Ядро не найдено", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            string slotDir = Path.Combine(_workBaseDir, $"slot_uid_{srv.Uid}");
            try { if (Directory.Exists(slotDir)) Directory.Delete(slotDir, true); } catch { }
            Directory.CreateDirectory(slotDir);

            var routeItems = GetActiveDomainRouteItems();
            var bridgeProcs = new List<Process>();

            if (engine == "xray" && !string.IsNullOrEmpty(_singBoxPath) && File.Exists(_singBoxPath))
            {
                for (int i = 0; i < routeItems.Count; i++)
                {
                    var rItem = routeItems[i];
                    string rp = rItem.Params.Proto.ToLowerInvariant();
                    if (rp is "hy2" or "hysteria2" or "tuic" or "wireguard")
                    {
                        int bPort = 41080 + ((srv.Uid * 10 + i) % 5000);
                        while (bPort < 65535 && SystemUtils.IsPortInUse(bPort)) bPort++;

                        string bJson = CoreConfigBuilder.BuildSingBoxConfigJson(
                            rItem.Params, bPort, _singBoxPath, _dnsRemoteUrl, false, false, null, isTest: true, opts: _transportOpts);
                        if (!string.IsNullOrEmpty(bJson))
                        {
                            string bFile = Path.Combine(slotDir, $"bridge_{i}.json");
                            await File.WriteAllTextAsync(bFile, bJson, new UTF8Encoding(false));
                            var bProc = CoreProcessRunner.StartHiddenCore(_singBoxPath, bFile, slotDir, Path.Combine(slotDir, $"bridge_{i}.log"));
                            if (bProc != null)
                            {
                                bridgeProcs.Add(bProc);
                                rItem.BridgePort = bPort;
                            }
                        }
                    }
                }
                if (bridgeProcs.Count > 0) await Task.Delay(200);
            }

            string cfgJson = engine == "xray"
                ? CoreConfigBuilder.BuildXrayConfigJson(p, targetPort, _xrayPath, _bypassRu, _dnsRemoteUrl, routeItems, isTest: false, opts: _transportOpts)
                : CoreConfigBuilder.BuildSingBoxConfigJson(p, targetPort, _singBoxPath, _dnsRemoteUrl, _bypassRu, _tunMode, routeItems, isTest: false, opts: _transportOpts);

            if (string.IsNullOrEmpty(cfgJson))
            {
                foreach (var bp in bridgeProcs) CoreProcessRunner.StopProcessSafe(bp);
                if (!silent) MessageBox.Show($"Протокол «{p.Proto}» не поддерживается ядром ({engine}).", "Ошибка конфигурации", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            string finalJson = Path.Combine(slotDir, "config.json");
            await File.WriteAllTextAsync(finalJson, cfgJson, new UTF8Encoding(false));

            if (!silent) SetStatus($"Запуск [{profName}] #{srv.Id} ({engine})...");

            string coreExe = engine == "xray" ? _xrayPath : _singBoxPath;
            string logFile = Path.Combine(slotDir, "core.log");
            var proc = CoreProcessRunner.StartHiddenCore(coreExe, finalJson, slotDir, logFile);

            if (proc == null)
            {
                foreach (var bp in bridgeProcs) CoreProcessRunner.StopProcessSafe(bp);
                if (!silent) MessageBox.Show($"Не удалось запустить процесс {engine}.", "Ошибка запуска", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            await Task.Delay(350);
            if (proc.HasExited)
            {
                foreach (var bp in bridgeProcs) CoreProcessRunner.StopProcessSafe(bp);
                string errLog = File.Exists(logFile) ? await File.ReadAllTextAsync(logFile, Encoding.UTF8) : "Нет вывода лога.";
                if (errLog.Length > 1200) errLog = errLog[^1200..];
                if (!silent)
                {
                    MessageBox.Show($"Ядро {engine} завершилось сразу после запуска:\n\n{errLog}", $"Ошибка ядра ({engine})", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    InvalidateServerRow(srv.Uid);
                }
                return false;
            }

            _runningSlots[srv.Uid] = new RunningSlotInfo
            {
                CoreProcess = proc,
                BridgeProcesses = bridgeProcs,
                LocalPort = targetPort,
                SlotDir = slotDir,
                IsTun = _tunMode,
                Engine = engine,
                Profile = profName,
                Server = srv
            };

            srv.Active = true;
            SaveDatabase(profName);
            UpdateSystemProxyState();
            _ = StartAsyncGeoCheckAsync(srv, targetPort);

            InvalidateServerRow(srv.Uid);
            if (!silent) SetStatus($"Активен [{profName}] #{srv.Id} ({engine}, порт {targetPort})");
            return true;
        }

        private void StopServerProxy(ServerNode srv, int rowIdx = -1, bool skipSave = false)
        {
            string profName = string.IsNullOrEmpty(srv.Profile) ? _currentProfile : srv.Profile;
            if (_runningSlots.TryGetValue(srv.Uid, out var info))
            {
                CoreProcessRunner.StopProcessSafe(info.CoreProcess);
                foreach (var bp in info.BridgeProcesses) CoreProcessRunner.StopProcessSafe(bp);
                try { if (Directory.Exists(info.SlotDir)) Directory.Delete(info.SlotDir, true); } catch { }
                _runningSlots.Remove(srv.Uid);
                _serverGeoCache.Remove(srv.Uid);
            }

            srv.Active = false;
            if (!skipSave) SaveDatabase(profName);
            UpdateSystemProxyState();
            InvalidateServerRow(srv.Uid);
        }

        private async Task RestoreAllProfilesActiveServersAsync()
        {
            bool tunStarted = false;
            foreach (var kv in _profileCache)
            {
                string profName = kv.Key;
                bool needSave = false;
                foreach (var srv in kv.Value.Servers)
                {
                    if (srv.Active)
                    {
                        if (_tunMode && tunStarted) { srv.Active = false; needSave = true; continue; }
                        srv.Active = false;
                        int rowIdx = profName == _currentProfile ? FindVisibleRowByUid(srv.Uid) : -1;
                        if (await StartServerProxyAsync(srv, rowIdx, silent: true))
                        {
                            if (_tunMode) tunStarted = true;
                        }
                        else needSave = true;
                    }
                }
                if (needSave) SaveDatabase(profName);
            }
            UpdateSystemProxyState();
            UpdateStats();
        }

        private void UpdateSystemProxyState()
        {
            if (_sysProxyMode && !_tunMode && _runningSlots.Count > 0)
            {
                var first = _runningSlots.Values.First();
                int httpPort = first.Engine == "xray" ? first.LocalPort + 10000 : first.LocalPort;
                SystemUtils.SetWindowsSystemProxy(true, $"127.0.0.1:{httpPort}");
                return;
            }
            SystemUtils.SetWindowsSystemProxy(false);
        }

        // ======================================================================
        // МНОГОПОТОЧНЫЙ ТЕСТЕР ПИНГА И СКОРОСТИ С ОТЛОЖЕННОЙ ОЧЕРЕДЬЮ
        // ======================================================================
        private async Task StartBatchTestAsync(bool onlySelected, string mode)
        {
            if (_isTesting)
            {
                if (onlySelected)
                {
                    var pending = GetSelectedServers();
                    if (pending.Count > 0)
                    {
                        if (_pendingBatchTest == null || _pendingBatchTest.Mode != mode || _pendingBatchTest.Profile != _currentProfile)
                            _pendingBatchTest = new PendingBatchJob { Mode = mode, Profile = _currentProfile };

                        var exUids = new HashSet<int>(_pendingBatchTest.Servers.Select(x => x.Uid));
                        foreach (var s in pending)
                        {
                            if (exUids.Add(s.Uid)) _pendingBatchTest.Servers.Add(s);
                            InvalidateServerRow(s.Uid);
                        }
                        string mLabel = mode == "speed" ? "теста скорости" : "теста пинга";
                        SetStatus($"В очереди для {mLabel}: {_pendingBatchTest.Servers.Count} шт. (Esc — отменить всё)");
                        return;
                    }
                }
                SetStatus("Тестирование уже выполняется. Нажмите Esc для остановки.");
                return;
            }

            var targets = onlySelected ? GetSelectedServers() : _visibleServers.ToList();
            if (targets.Count == 0)
            {
                SetStatus("Нет серверов для проверки.");
                return;
            }

            await ExecuteBatchTargetsAsync(targets, _currentProfile, mode);
        }

        private async Task ExecuteBatchTargetsAsync(List<ServerNode> targets, string profName, string mode)
        {
            _isTesting = true;
            _testMode = mode;
            _testCts = new CancellationTokenSource();
            var ct = _testCts.Token;

            _testingUids.Clear();
            foreach (var s in targets)
            {
                _testingUids.Add(s.Uid);
                InvalidateServerRow(s.Uid);
            }

            int maxWorkers = mode == "speed" ? 1 : Math.Max(1, _pingMaxWorkers);
            int total = targets.Count;
            int done = 0;
            int alive = 0;

            SetStatus(mode == "speed"
                ? $"Запуск теста скорости (1 поток): 0 / {total} (Esc — стоп)"
                : $"Запуск проверки пинга ({maxWorkers} потоков, режим: {_testSpecStr}): 0 / {total} (Esc — стоп)");

            using var sem = new SemaphoreSlim(maxWorkers);
            var tasks = targets.Select(async (srv, idx) =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (ct.IsCancellationRequested) return;
                    var urls = BuildTestPlanForServer(mode);
                    var (val, badge) = await TestSingleServerCoreAsync(srv, mode, urls, idx, ct);

                    int d = Interlocked.Increment(ref done);
                    if (val > 0) Interlocked.Increment(ref alive);

                    BeginInvoke(() =>
                    {
                        _testingUids.Remove(srv.Uid);
                        if (mode == "speed")
                        {
                            srv.Speed = val > 0 ? $"{val:F1} Мбит/с" : badge;
                            srv.SpeedHistory = AppendTestHistory(srv.SpeedHistory, srv.Speed);
                        }
                        else
                        {
                            srv.Ping = val > 0 ? $"{val} мс{badge}" : "Таймаут";
                            srv.PingHistory = AppendTestHistory(srv.PingHistory, srv.Ping);
                        }

                        InvalidateServerRow(srv.Uid);
                        if (d % 5 == 0) SaveDatabase(profName);
                        SetStatus(mode == "speed"
                            ? $"Тест скорости (1 поток): {d} / {total} | Успешных: {alive} (Esc — стоп)"
                            : $"Проверка пинга ({maxWorkers} потоков): {d} / {total} | Рабочих: {alive} (Esc — стоп)");
                    });
                }
                catch (OperationCanceledException)
                {
                    BeginInvoke(() =>
                    {
                        _testingUids.Remove(srv.Uid);
                        if (mode == "speed") srv.Speed = "Прерван"; else srv.Ping = "Прерван";
                        InvalidateServerRow(srv.Uid);
                    });
                }
                finally
                {
                    sem.Release();
                }
            });

            try { await Task.WhenAll(tasks); } catch { }

            _testingUids.Clear();
            SaveDatabase(profName);
            _isTesting = false;
            bool wasCanceled = ct.IsCancellationRequested;
            _testCts?.Dispose();
            _testCts = null;

            if (!wasCanceled && _pendingBatchTest != null)
            {
                var pJob = _pendingBatchTest;
                _pendingBatchTest = null;
                await ExecuteBatchTargetsAsync(pJob.Servers, pJob.Profile, pJob.Mode);
                return;
            }

            SetStatus(wasCanceled
                ? $"Тестирование прервано (Esc). Проверено: {done} из {total}, успешных: {alive}"
                : $"Тест завершён. Проверено: {done} из {total}, успешных: {alive}");
        }

        private void RequestStopTest()
        {
            if (_pendingBatchTest != null)
            {
                var oldPending = _pendingBatchTest.Servers;
                _pendingBatchTest = null;
                foreach (var s in oldPending) InvalidateServerRow(s.Uid);
            }
            if (_isTesting)
            {
                _testCts?.Cancel();
                SetStatus("Остановка тестирования...");
            }
        }

        private async Task<(double val, string badge)> TestSingleServerCoreAsync(
            ServerNode srv, string mode, List<string> urls, int workerOffset, CancellationToken ct)
        {
            var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts);
            if (p == null) return (-1, "О-0");

            string engine = CoreConfigBuilder.ChooseEngineForServer(p, _xrayPath, _singBoxPath, forceTun: false);
            if (string.IsNullOrEmpty(engine)) return (-1, "О-0");

            if (_runningSlots.TryGetValue(srv.Uid, out var runningSlot) && runningSlot.CoreProcess != null && !runningSlot.CoreProcess.HasExited)
            {
                int activePort = runningSlot.LocalPort;
                if (mode == "speed")
                {
                    int streams = (p.Net == "xhttp" || p.Net == "splithttp") ? 1 : 3;
                    using var client = NativeNetworkTester.CreateSocks5HttpClient(activePort, TimeSpan.FromSeconds(_speedTestTimeoutSec + 2));
                    long maxBytes = 0;
                    foreach (var u in urls)
                    {
                        var (mbps, bytes) = await NativeNetworkTester.MeasureMultiStreamSpeedWithClientAsync(client, u, _speedTestTimeoutSec, ct, streams);
                        if (mbps > 0) return (mbps, "");
                        if (bytes > maxBytes) maxBytes = bytes;
                    }
                    string badge = maxBytes <= 0 ? "О-0" : (maxBytes < 1024 ? $"О-{maxBytes}Б" : $"О-{maxBytes / 1024.0:F1}КБ");
                    return (-1, badge);
                }
                else
                {
                    using var client = NativeNetworkTester.CreateSocks5HttpClient(activePort, TimeSpan.FromMilliseconds(_pingTimeoutMs));
                    double sum = 0;
                    int okCnt = 0;
                    for (int i = 0; i < urls.Count; i++)
                    {
                        int ms = await NativeNetworkTester.MeasureSinglePingWithClientAsync(client, urls[i], _pingTimeoutMs, ct);
                        if (ms > 0) { okCnt++; sum += ms; }
                    }
                    if (okCnt > 0)
                        return (Math.Round(sum / okCnt), urls.Count > 1 ? $" ({okCnt}/{urls.Count})" : "");
                    return (-1, "");
                }
            }

            if (p.Proto is not ("hy2" or "tuic" or "wireguard"))
            {
                if (!await SystemUtils.CheckTcpPortQuickAsync(p.Addr, p.Port, 3500))
                    return (-1, "О-0");
            }

            int tempPort = 33080 + ((srv.Uid + workerOffset * 37) % 2000);
            while (tempPort < 65000 && (!_reservedTestPorts.TryAdd(tempPort, 0) || SystemUtils.IsPortInUse(tempPort)))
            {
                _reservedTestPorts.TryRemove(tempPort, out _);
                tempPort++;
            }

            string wDir = Path.Combine(_workBaseDir, $"t_{srv.Uid}_{tempPort}");
            try { if (Directory.Exists(wDir)) Directory.Delete(wDir, true); } catch { }
            Directory.CreateDirectory(wDir);

            Process? proc = null;
            try
            {
                string cfgJson = engine == "xray"
                    ? CoreConfigBuilder.BuildXrayConfigJson(p, tempPort, _xrayPath, false, _dnsRemoteUrl, null, isTest: true, opts: _transportOpts)
                    : CoreConfigBuilder.BuildSingBoxConfigJson(p, tempPort, _singBoxPath, _dnsRemoteUrl, false, false, null, isTest: true, opts: _transportOpts);

                if (string.IsNullOrEmpty(cfgJson))
                    return (-1, "О-0");

                string cfgFile = Path.Combine(wDir, "config.json");
                await File.WriteAllTextAsync(cfgFile, cfgJson, new UTF8Encoding(false), ct);

                string coreExe = engine == "xray" ? _xrayPath : _singBoxPath;
                proc = CoreProcessRunner.StartHiddenCore(coreExe, cfgFile, wDir, Path.Combine(wDir, "core.log"));
                if (proc == null)
                    return (-1, "О-0");

                for (int i = 0; i < 15; i++)
                {
                    if (proc.HasExited || ct.IsCancellationRequested) return (-1, "О-0");
                    if (SystemUtils.IsPortInUse(tempPort)) break;
                    await Task.Delay(150, ct);
                }

                if (mode == "speed")
                {
                    int streams = (p.Net == "xhttp" || p.Net == "splithttp") ? 1 : 3;
                    using var client = NativeNetworkTester.CreateSocks5HttpClient(tempPort, TimeSpan.FromSeconds(_speedTestTimeoutSec + 2));
                    long maxBytes = 0;
                    foreach (var u in urls)
                    {
                        var (mbps, bytes) = await NativeNetworkTester.MeasureMultiStreamSpeedWithClientAsync(client, u, _speedTestTimeoutSec, ct, streams);
                        if (mbps > 0) return (mbps, "");
                        if (bytes > maxBytes) maxBytes = bytes;
                    }
                    string badge = maxBytes <= 0 ? "О-0" : (maxBytes < 1024 ? $"О-{maxBytes}Б" : $"О-{maxBytes / 1024.0:F1}КБ");
                    return (-1, badge);
                }
                else
                {
                    using var client = NativeNetworkTester.CreateSocks5HttpClient(tempPort, TimeSpan.FromMilliseconds(_pingTimeoutMs));
                    double sum = 0;
                    int okCnt = 0;
                    for (int i = 0; i < urls.Count; i++)
                    {
                        int ms = await NativeNetworkTester.MeasureSinglePingWithClientAsync(client, urls[i], _pingTimeoutMs, ct);
                        if (ms > 0)
                        {
                            okCnt++;
                            sum += ms;
                        }
                    }
                    if (okCnt > 0)
                    {
                        double avg = Math.Round(sum / okCnt);
                        string tag = urls.Count > 1 ? $" ({okCnt}/{urls.Count})" : "";
                        return (avg, tag);
                    }
                    return (-1, "");
                }
            }
            finally
            {
                CoreProcessRunner.StopProcessSafe(proc);
                _reservedTestPorts.TryRemove(tempPort, out _);
                try { Directory.Delete(wDir, true); } catch { }
            }
        }

        private List<string> BuildTestPlanForServer(string mode)
        {
            if (mode == "speed")
            {
                var baseSp = _speedTestUrl.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
                if (!baseSp.Any(u => u.Contains("cachefly", StringComparison.OrdinalIgnoreCase)))
                    baseSp.Add("https://cachefly.cachefly.net/10mb.test");
                if (baseSp.Count <= 1) return baseSp;
                _speedUrlRotateIdx = (_speedUrlRotateIdx + 1) % baseSp.Count;
                return Enumerable.Range(0, baseSp.Count).Select(i => baseSp[(_speedUrlRotateIdx + i) % baseSp.Count]).ToList();
            }

            var basePing = _pingTestUrlsStr.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            if (basePing.Count == 0) basePing.Add("http://cp.cloudflare.com/generate_204");
            if (basePing.Count > 1)
            {
                _pingUrlRotateIdx = (_pingUrlRotateIdx + 1) % basePing.Count;
                basePing = Enumerable.Range(0, basePing.Count).Select(i => basePing[(_pingUrlRotateIdx + i) % basePing.Count]).ToList();
            }

            int passes = 1, uCnt = 1;
            string raw = _edtTestSpec.Text.Trim();
            if (!string.IsNullOrEmpty(raw) && raw != "0")
            {
                var parts = Regex.Split(raw, @"[\s,xX*]+");
                if (parts.Length >= 1)
                {
                    var mRange = Regex.Match(parts[0], @"^(\d+)-(\d+)$");
                    if (mRange.Success)
                    {
                        int minP = Math.Max(1, int.Parse(mRange.Groups[1].Value));
                        int maxP = Math.Max(minP, int.Parse(mRange.Groups[2].Value));
                        passes = Random.Shared.Next(minP, maxP + 1);
                    }
                    else if (int.TryParse(parts[0], out int p1) && p1 > 0)
                        passes = p1;
                }
                if (parts.Length >= 2 && int.TryParse(parts[1], out int p2) && p2 > 0)
                    uCnt = p2;
            }

            var plan = new List<string>();
            for (int p = 0; p < passes; p++)
                for (int u = 0; u < uCnt; u++)
                    plan.Add(basePing[u % basePing.Count]);
            return plan;
        }

        private async Task StartAsyncGeoCheckAsync(ServerNode srv, int localPort)
        {
            if (string.IsNullOrEmpty(_geoCheckUrl)) return;
            var urls = _geoCheckUrl.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            if (urls.Count == 0) return;

            _serverGeoCache[srv.Uid] = "...";
            UpdateStats();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            string country = await NativeNetworkTester.CheckExitCountryAsync(localPort, urls, cts.Token);
            if (_runningSlots.ContainsKey(srv.Uid))
            {
                _serverGeoCache[srv.Uid] = country;
                UpdateStats();
            }
        }

        // ======================================================================
        // ФОНОВЫЙ МОНИТОРИНГ («ЖИВОЙ ПУЛЬС») И AUTO-FAILOVER
        // ======================================================================
        private async Task BgMonitorTickAsync()
        {
            if (!_bgMonEnabled || _isTesting || _bgMonRunning || DateTime.Now < _bgMonNextRun) return;
            _bgMonRunning = true;
            _bgMonNextRun = DateTime.Now.AddSeconds(_bgMonIntervalSec);

            try
            {
                var candidates = new List<ServerNode>();
                foreach (var kv in _profileCache)
                {
                    if (_bgMonProfile == "<Неактивные>" && kv.Key == _currentProfile) continue;
                    if (_bgMonProfile != "<Неактивные>" && _bgMonProfile != "<Все профили>" && kv.Key != _bgMonProfile) continue;

                    foreach (var srv in kv.Value.Servers)
                    {
                        string pStr = srv.Ping.Trim();
                        bool isEmpty = pStr is "" or "—";
                        bool isTout = pStr is "Таймаут" or "Ошибка" or "Прерван";
                        if (_bgMonFilter == 1 && !(isEmpty || isTout)) continue;
                        if (_bgMonFilter == 2 && !isTout) continue;
                        if (_bgMonFilter == 3 && !isEmpty) continue;
                        candidates.Add(srv);
                    }
                }

                if (candidates.Count == 0) return;
                var picked = candidates.OrderBy(_ => Random.Shared.Next()).Take(_bgMonBatchSize).ToList();
                var pUrls = BuildTestPlanForServer("ping").Take(1).ToList();

                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(_bgMonTimeoutMs + 4000));
                for (int i = 0; i < picked.Count; i++)
                {
                    var srv = picked[i];
                    var (val, _) = await TestSingleServerCoreAsync(srv, "ping", pUrls, i + 10, cts.Token);
                    string newPing = val > 0 ? (_bgMonNoDigits ? "🟢 Живой" : $"{val} мс") : "Таймаут";
                    srv.Ping = newPing;

                    if (srv.Profile == _currentProfile)
                    {
                        BeginInvoke(() => InvalidateServerRow(srv.Uid));
                    }
                    SaveDatabase(srv.Profile);
                }
            }
            catch { }
            finally { _bgMonRunning = false; }
        }

        private async Task FailoverCheckTickAsync()
        {
            if (!_autoFailover || _isTesting || _isAutoRotating || _failoverChecking || _runningSlots.Count == 0) return;
            _failoverChecking = true;

            try
            {
                var pUrl = BuildTestPlanForServer("ping").FirstOrDefault() ?? "http://cp.cloudflare.com/generate_204";
                foreach (var kv in _runningSlots.ToList())
                {
                    int uid = kv.Key;
                    var info = kv.Value;

                    if (info.CoreProcess == null || info.CoreProcess.HasExited)
                    {
                        _failoverStrikes.Remove(uid);
                        await TriggerFailoverSwitchAsync(uid);
                        return;
                    }

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                    int ms = await NativeNetworkTester.MeasureSinglePingAsync(info.LocalPort, pUrl, 6000, cts.Token);
                    if (ms > 0)
                    {
                        _failoverStrikes[uid] = 0;
                    }
                    else
                    {
                        int strikes = (_failoverStrikes.TryGetValue(uid, out int st) ? st : 0) + 1;
                        _failoverStrikes[uid] = strikes;
                        if (strikes >= 2)
                        {
                            _failoverStrikes.Remove(uid);
                            await TriggerFailoverSwitchAsync(uid);
                            return;
                        }
                        SetStatus($"⚠ Потеря ответа от #{info.Server.Id} «{info.Server.Name}» (попытка 1/2)...");
                    }
                }
            }
            catch { }
            finally { _failoverChecking = false; }
        }

        private async Task TriggerFailoverSwitchAsync(int failedUid)
        {
            if (!_runningSlots.TryGetValue(failedUid, out var info)) return;
            var oldSrv = info.Server;
            int targetPort = info.LocalPort;

            var candidates = _servers.Where(s => s.Uid != failedUid && !_runningSlots.ContainsKey(s.Uid) && s.Fav)
                .Concat(_profileCache.Where(kv => kv.Key != _currentProfile)
                                     .SelectMany(kv => kv.Value.Servers)
                                     .Where(s => s.Uid != failedUid && !_runningSlots.ContainsKey(s.Uid) && s.Fav))
                .OrderBy(s => ParsePingSortValue(s.Ping))
                .ToList();

            if (candidates.Count == 0)
            {
                SetStatus($"⚠ Обрыв на «{oldSrv.Name}», но нет доступных резервных ⭐ серверов!");
                return;
            }

            StopServerProxy(oldSrv);
            InvalidateServerRow(oldSrv.Uid);

            foreach (var cand in candidates)
            {
                int prevPort = cand.LocalPort;
                cand.LocalPort = targetPort;

                if (await StartServerProxyAsync(cand, silent: true))
                {
                    InvalidateServerRow(cand.Uid);
                    SaveDatabase(cand.Profile);
                    UpdateSystemProxyState();
                    UpdateStats();

                    string msgText = $"Обрыв: #{oldSrv.Id} «{oldSrv.Name}»\nНовый: ⭐ [{cand.Profile}] #{cand.Id} «{cand.Name}» (порт {targetPort})";
                    SetStatus($"🛡 Auto-Failover: переключено на ⭐ [{cand.Profile}] #{cand.Id} «{cand.Name}»");
                    ToastNotificationForm.ShowToast(this, "🛡 Auto-Failover — Резервный сервер", msgText, 6000, isWarning: false);
                    return;
                }
                cand.LocalPort = prevPort;
            }

            UpdateStats();
            string errMsg = $"Обрыв на «{oldSrv.Name}».\nНи один из резервных ⭐ серверов ({candidates.Count} шт.) не запустился.";
            SetStatus("⚠ Auto-Failover: " + errMsg.Replace("\n", " "));
            ToastNotificationForm.ShowToast(this, "⚠ Auto-Failover — Ошибка переключения", errMsg, 7000, isWarning: true);
        }
    }
}
