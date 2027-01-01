// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 3 из 6
// ==============================================================================
// Файл: NetworkAndProcesses.cs
// Содержит: нативный тестер пинга и скорости на HttpClient (с переиспользованием
// клиента в рамках теста узла), загрузчик подписок по HTTP/HTTPS URL,
// проверку страны выхода (GeoCheck), управление процессами ядер через WinAPI
// (без устаревшего wmic.exe и медленного powershell.exe), всплывающие
// уведомления-тосты и загрузчик баз GeoIP / GeoSite.
// ==============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HiddifyMulti
{
    // ==========================================================================
    // НАТИВНЫЙ МНОГОПОТОЧНЫЙ ТЕСТЕР ПИНГА, СКОРОСТИ И ГЕОЛОКАЦИИ (HTTPCLIENT)
    // ==========================================================================
    public static class NativeNetworkTester
    {
        public static HttpClient CreateSocks5HttpClient(int socksPort, TimeSpan timeout)
        {
            var handler = new SocketsHttpHandler
            {
                Proxy = new WebProxy($"socks5://127.0.0.1:{socksPort}"),
                UseProxy = true,
                AllowAutoRedirect = true,
                PooledConnectionLifetime = TimeSpan.FromSeconds(30),
                ConnectTimeout = TimeSpan.FromSeconds(8),
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
            handler.SslOptions.EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13;
            handler.SslOptions.ApplicationProtocols = new List<System.Net.Security.SslApplicationProtocol>
            {
                System.Net.Security.SslApplicationProtocol.Http11
            };

            var client = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = timeout,
                DefaultRequestVersion = HttpVersion.Version11,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            return client;
        }

        public static async Task<string> DownloadSubscriptionTextAsync(string url, int? socksPort, CancellationToken ct)
        {
            HttpClient client;
            if (socksPort.HasValue)
            {
                client = CreateSocks5HttpClient(socksPort.Value, TimeSpan.FromSeconds(25));
            }
            else
            {
                var handler = new SocketsHttpHandler
                {
                    AllowAutoRedirect = true,
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
                };
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                handler.SslOptions.EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13;

                client = new HttpClient(handler, disposeHandler: true)
                {
                    Timeout = TimeSpan.FromSeconds(25)
                };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("HiddifyNext/2.5.7 (Windows) like ClashMeta v2ray");
                client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            }

            using (client)
            {
                using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync(ct);
            }
        }

        public static async Task<int> MeasureSinglePingAsync(int socksPort, string targetUrl, int timeoutMs, CancellationToken ct)
        {
            using var client = CreateSocks5HttpClient(socksPort, TimeSpan.FromMilliseconds(timeoutMs));
            return await MeasureSinglePingWithClientAsync(client, targetUrl, timeoutMs, ct);
        }

        public static async Task<int> MeasureSinglePingWithClientAsync(HttpClient client, string targetUrl, int timeoutMs, CancellationToken ct)
        {
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(timeoutMs);

                var sw = Stopwatch.StartNew();
                using var resp = await client.GetAsync(targetUrl, HttpCompletionOption.ResponseHeadersRead, reqCts.Token);
                sw.Stop();

                int code = (int)resp.StatusCode;
                if (code >= 200 && code < 400)
                    return Math.Max(1, (int)sw.ElapsedMilliseconds);
            }
            catch { }
            return -1;
        }

        public static async Task<(double mbps, long bytes)> MeasureMultiStreamSpeedAsync(
            int socksPort, string targetUrl, int timeoutSec, CancellationToken ct)
        {
            using var client = CreateSocks5HttpClient(socksPort, TimeSpan.FromSeconds(timeoutSec + 4));
            return await MeasureMultiStreamSpeedWithClientAsync(client, targetUrl, timeoutSec, ct);
        }

        public static async Task<(double mbps, long bytes)> MeasureMultiStreamSpeedWithClientAsync(
            HttpClient client, string targetUrl, int timeoutSec, CancellationToken ct, int parallelStreams = 3)
        {
            long totalBytes = 0;
            long firstByteTicks = 0;
            var sw = Stopwatch.StartNew();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
            var linkedToken = timeoutCts.Token;

            var tasks = Enumerable.Range(0, parallelStreams).Select(async _ =>
            {
                try
                {
                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(linkedToken);
                    headerCts.CancelAfter(TimeSpan.FromSeconds(4));

                    using var resp = await client.GetAsync(targetUrl, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);
                    int code = (int)resp.StatusCode;
                    if (code != 200 && code != 206) return;

                    await using var stream = await resp.Content.ReadAsStreamAsync(linkedToken);
                    byte[] buffer = new byte[65536];
                    while (!linkedToken.IsCancellationRequested)
                    {
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, linkedToken);
                        if (read <= 0) break;
                        Interlocked.CompareExchange(ref firstByteTicks, sw.ElapsedTicks, 0);
                        Interlocked.Add(ref totalBytes, read);
                    }
                }
                catch { }
            });

            await Task.WhenAll(tasks);
            sw.Stop();

            long fbt = Interlocked.Read(ref firstByteTicks);
            double transferSec = fbt > 0
                ? (sw.ElapsedTicks - fbt) / (double)Stopwatch.Frequency
                : sw.Elapsed.TotalSeconds;
            transferSec = Math.Max(0.25, transferSec);

            if (totalBytes >= 8192)
            {
                double mbps = Math.Round((totalBytes * 8.0) / (transferSec * 1_000_000.0), 1);
                return (mbps, totalBytes);
            }

            // Повторяем в 1 поток только если сервер ответил (отдал > 0 байт), но оборвал при 3 потоках
            if (parallelStreams > 1 && totalBytes > 0 && !ct.IsCancellationRequested)
                return await MeasureMultiStreamSpeedWithClientAsync(client, targetUrl, Math.Min(timeoutSec, 8), ct, parallelStreams: 1);

            return (-1.0, totalBytes);
        }

        public static async Task<string> CheckExitCountryAsync(int socksPort, List<string> geoUrls, CancellationToken ct)
        {
            using var client = CreateSocks5HttpClient(socksPort, TimeSpan.FromSeconds(8));
            foreach (var url in geoUrls)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    string json = await client.GetStringAsync(url, ct);
                    using var doc = JsonDocument.Parse(json);
                    var r = doc.RootElement;

                    if (r.TryGetProperty("country", out var c1) && !string.IsNullOrWhiteSpace(c1.GetString()))
                        return c1.GetString()!.Trim();
                    if (r.TryGetProperty("country_name", out var c2) && !string.IsNullOrWhiteSpace(c2.GetString()))
                        return c2.GetString()!.Trim();
                }
                catch { }
            }
            return "?";
        }
    }

    // ==========================================================================
    // УПРАВЛЕНИЕ ПРОЦЕССАМИ ЯДЕР (XRAY / SING-BOX) И ГИБРИДНЫМИ МОСТАМИ
    // ==========================================================================
    public static class CoreProcessRunner
    {
        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass, ref PROCESS_BASIC_INFORMATION processInformation, int processInformationLength, out int returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, [Out] byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr Reserved1;
            public IntPtr PebBaseAddress;
            public IntPtr Reserved2_0;
            public IntPtr Reserved2_1;
            public IntPtr UniqueProcessId;
            public IntPtr Reserved3;
        }

        private static string GetProcessCommandLineNative(Process proc)
        {
            try
            {
                IntPtr hProc = proc.Handle;
                var pbi = new PROCESS_BASIC_INFORMATION();
                if (NtQueryInformationProcess(hProc, 0, ref pbi, Marshal.SizeOf(pbi), out _) != 0 || pbi.PebBaseAddress == IntPtr.Zero)
                    return "";

                byte[] ptrBuf = new byte[IntPtr.Size];
                if (!ReadProcessMemory(hProc, pbi.PebBaseAddress + 0x20, ptrBuf, ptrBuf.Length, out _))
                    return "";
                IntPtr procParams = (IntPtr)BitConverter.ToInt64(ptrBuf, 0);

                byte[] uniStrBuf = new byte[16];
                if (!ReadProcessMemory(hProc, procParams + 0x70, uniStrBuf, uniStrBuf.Length, out _))
                    return "";

                ushort len = BitConverter.ToUInt16(uniStrBuf, 0);
                IntPtr cmdBufPtr = (IntPtr)BitConverter.ToInt64(uniStrBuf, 8);
                if (len == 0 || cmdBufPtr == IntPtr.Zero) return "";

                byte[] cmdBytes = new byte[len];
                if (!ReadProcessMemory(hProc, cmdBufPtr, cmdBytes, cmdBytes.Length, out _))
                    return "";

                return Encoding.Unicode.GetString(cmdBytes);
            }
            catch
            {
                return "";
            }
        }

        public static Process? StartHiddenCore(string exePath, string configPath, string workDir, string logFile)
        {
            StreamWriter? logStream = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"run -c \"{configPath}\"",
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                logStream = new StreamWriter(logFile, append: false, Encoding.UTF8) { AutoFlush = true };

                var streamRef = logStream;
                proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (streamRef) { try { streamRef.WriteLine(e.Data); } catch { } } };
                proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (streamRef) { try { streamRef.WriteLine(e.Data); } catch { } } };
                proc.Exited += (_, _) => { lock (streamRef) { try { streamRef.Dispose(); } catch { } } };

                if (!proc.Start())
                {
                    logStream.Dispose();
                    return null;
                }

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                return proc;
            }
            catch
            {
                try { logStream?.Dispose(); } catch { }
                return null;
            }
        }

        public static void StopProcessSafe(Process? proc)
        {
            if (proc == null) return;
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(1500);
                }
            }
            catch { }
            finally
            {
                try { proc.Dispose(); } catch { }
            }
        }

        public static void KillOrphanedCores(string workBaseDir)
        {
            string needle = workBaseDir.ToLowerInvariant();
            foreach (string procName in new[] { "xray", "sing-box" })
            {
                try
                {
                    foreach (var proc in Process.GetProcessesByName(procName))
                    {
                        using (proc)
                        {
                            string cmd = GetProcessCommandLineNative(proc).ToLowerInvariant();
                            if (!string.IsNullOrEmpty(cmd) && cmd.Contains(needle))
                            {
                                try { proc.Kill(true); } catch { }
                            }
                        }
                    }
                }
                catch { }
            }
        }
    }

    // ==========================================================================
    // ЗАГРУЗЧИК БАЗ МАРШРУТИЗАЦИИ GEOIP И GEOSITE (ДЛЯ XRAY И SING-BOX)
    // ==========================================================================
    public static class GeoDatabaseUpdater
    {
        public static async Task UpdateGeoDatabasesAsync(
            Form owner, string configIni, string xrayPath, string singBoxPath,
            int? activeProxyPort, Action<string> setStatus)
        {
            string defXrayIp = "https://github.com/Loyalsoldier/v2ray-rules-dat/releases/latest/download/geoip.dat";
            string defXraySite = "https://github.com/Loyalsoldier/v2ray-rules-dat/releases/latest/download/geosite.dat";
            string defSbIp = "https://github.com/SagerNet/sing-geoip/raw/refs/heads/rule-set/geoip-ru.srs";
            string defSbSite = "https://github.com/SagerNet/sing-geosite/raw/refs/heads/rule-set/geosite-category-ru.srs";
            string defSbAds = "https://github.com/SagerNet/sing-geosite/raw/refs/heads/rule-set/geosite-category-ads-all.srs";

            string urlXrayIp = IniHelper.Read(configIni, "Geo", "XrayGeoIpUrl", defXrayIp).Trim();
            string urlXraySite = IniHelper.Read(configIni, "Geo", "XrayGeoSiteUrl", defXraySite).Trim();
            string urlSbIp = IniHelper.Read(configIni, "Geo", "SbGeoIpRuUrl", defSbIp).Trim();
            string urlSbSite = IniHelper.Read(configIni, "Geo", "SbGeoSiteRuUrl", defSbSite).Trim();
            string urlSbAds = IniHelper.Read(configIni, "Geo", "SbGeoSiteAdsUrl", defSbAds).Trim();

            var tasks = new List<(string name, string url, string dest, long minBytes)>();

            if (!string.IsNullOrEmpty(xrayPath) && File.Exists(xrayPath))
            {
                string xrayDir = Path.GetDirectoryName(xrayPath) ?? "";
                if (!string.IsNullOrEmpty(urlXrayIp))
                    tasks.Add(("Xray: geoip.dat", urlXrayIp, Path.Combine(xrayDir, "geoip.dat"), 3000000));
                if (!string.IsNullOrEmpty(urlXraySite))
                    tasks.Add(("Xray: geosite.dat", urlXraySite, Path.Combine(xrayDir, "geosite.dat"), 3000000));
            }

            if (!string.IsNullOrEmpty(singBoxPath) && File.Exists(singBoxPath))
            {
                string sbDir = Path.GetDirectoryName(singBoxPath) ?? "";
                string sbRuleDir = Path.Combine(sbDir, "rule-set");
                Directory.CreateDirectory(sbRuleDir);
                if (!string.IsNullOrEmpty(urlSbIp))
                    tasks.Add(("sing-box: geoip-ru.srs", urlSbIp, Path.Combine(sbRuleDir, "geoip-ru.srs"), 1024));
                if (!string.IsNullOrEmpty(urlSbSite))
                    tasks.Add(("sing-box: geosite-ru.srs", urlSbSite, Path.Combine(sbRuleDir, "geosite-ru.srs"), 1024));
                if (!string.IsNullOrEmpty(urlSbAds))
                    tasks.Add(("sing-box: geosite-ads.srs", urlSbAds, Path.Combine(sbRuleDir, "geosite-category-ads-all.srs"), 1024));
            }

            if (tasks.Count == 0)
            {
                MessageBox.Show(owner, "Не найдены исполняемые файлы xray.exe или sing-box.exe (или очищены URL в секции [Geo]).",
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string viaMsg = activeProxyPort.HasValue
                ? $"Загрузка пойдёт через активный локальный прокси (порт {activeProxyPort.Value})."
                : "Загрузка пойдёт напрямую (при необходимости включите любой прокси).";

            if (MessageBox.Show(owner,
                $"Будет загружено файлов баз маршрутизации: {tasks.Count} шт.\n{viaMsg}\n\nПроцесс может занять 20–60 секунд. Продолжить?",
                "Обновление GeoIP / GeoSite", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            int okCnt = 0;
            var errList = new List<string>();

            using var client = activeProxyPort.HasValue
                ? NativeNetworkTester.CreateSocks5HttpClient(activeProxyPort.Value, TimeSpan.FromMinutes(5))
                : new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

            for (int i = 0; i < tasks.Count; i++)
            {
                var t = tasks[i];
                setStatus($"Скачивание ({i + 1}/{tasks.Count}): {t.name} (ждите завершения)...");
                string tmpDest = t.dest + ".tmp";
                try { if (File.Exists(tmpDest)) File.Delete(tmpDest); } catch { }

                try
                {
                    byte[] data = await client.GetByteArrayAsync(t.url);
                    if (data.Length >= t.minBytes)
                    {
                        await File.WriteAllBytesAsync(tmpDest, data);
                        File.Move(tmpDest, t.dest, true);
                        okCnt++;
                    }
                    else
                    {
                        errList.Add($"{t.name} (слишком маленький размер: {data.Length} Б)");
                    }
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(tmpDest)) File.Delete(tmpDest); } catch { }
                    errList.Add($"{t.name} ({ex.Message})");
                }
            }

            setStatus($"Обновление баз GeoIP/GeoSite завершено: успешно {okCnt} из {tasks.Count}");
            string summary = $"Успешно загружено файлов: {okCnt} из {tasks.Count}";
            if (errList.Count > 0)
                summary += "\n\nОшибки:\n• " + string.Join("\n• ", errList);

            MessageBox.Show(owner, summary, "Результат обновления баз", MessageBoxButtons.OK,
                errList.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
    }

    // ==========================================================================
    // НЕБЛОКИРУЮЩЕЕ ВСПЛЫВАЮЩЕЕ УВЕДОМЛЕНИЕ-ТОСТ (АНАЛОГ WS_EX_NOACTIVATE)
    // ==========================================================================
    public class ToastNotificationForm : Form
    {
        private static ToastNotificationForm? _activeToast;
        private readonly System.Windows.Forms.Timer _closeTimer;

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        private ToastNotificationForm(string title, string bodyText, int durationMs, bool isWarning)
        {
            FormBorderStyle = FormBorderStyle.FixedSingle;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = isWarning ? Color.FromArgb(59, 24, 24) : Color.FromArgb(30, 36, 43);
            Padding = new Padding(14, 10, 14, 10);
            Width = 350;

            var lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = isWarning ? Color.FromArgb(255, 123, 114) : Color.FromArgb(88, 166, 255),
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                Location = new Point(14, 10)
            };

            var lblBody = new Label
            {
                Text = bodyText,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.White,
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                Location = new Point(14, lblTitle.Bottom + 6)
            };

            Controls.Add(lblTitle);
            Controls.Add(lblBody);

            Height = lblBody.Bottom + 14;
            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);

            EventHandler closeClick = (_, _) => CloseToast();
            Click += closeClick;
            lblTitle.Click += closeClick;
            lblBody.Click += closeClick;

            _closeTimer = new System.Windows.Forms.Timer { Interval = Math.Max(1000, durationMs) };
            _closeTimer.Tick += (_, _) => CloseToast();
            _closeTimer.Start();
        }

        public static void ShowToast(Control owner, string title, string bodyText, int durationMs = 6000, bool isWarning = false)
        {
            if (owner.InvokeRequired)
            {
                owner.BeginInvoke(() => ShowToast(owner, title, bodyText, durationMs, isWarning));
                return;
            }
            _activeToast?.CloseToast();
            _activeToast = new ToastNotificationForm(title, bodyText, durationMs, isWarning);
            _activeToast.Show();
        }

        private void CloseToast()
        {
            _closeTimer.Stop();
            _closeTimer.Dispose();
            if (_activeToast == this) _activeToast = null;
            Close();
            Dispose();
        }
    }
}
