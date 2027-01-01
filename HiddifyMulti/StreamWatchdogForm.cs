// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 6 из 6 (ФИНАЛ)
// ==============================================================================
// Файл: StreamWatchdogForm.cs
// Инструкция: переименуйте в StreamWatchdogForm.cs и положите в папку проекта.
// Содержит: встроенный 5-минутный монитор стабильности потока и джиттера
// с плавным графиком скорости (нативный System.Drawing + HttpClient, без curl.exe).
// ==============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class StreamWatchdogForm : Form
    {
        private const float MaxGraphMbps = 60.0f;
        private const int TickMs = 200;          // 5 точек в секунду
        private const int MaxPoints = 1500;      // 1500 точек * 0.2с = 5 минут истории
        private const int StallTimeoutMs = 2500; // Фриз > 2.5 сек = фиксация зависания

        private readonly List<string> _serverUrls = new();
        private readonly List<string> _serverNames = new();

        private readonly object _stateLock = new();
        private readonly List<float> _history = new();
        private readonly List<(int idx, string type)> _events = new();

        private CancellationTokenSource? _streamCts;
        private bool _isRunning = true;
        private float _smoothMbps = 0f;
        private long _bytesSinceLastTick = 0;
        private double _totalBytes = 0;
        private double _sessionBytes = 0;
        private DateTime _sessionStart = DateTime.Now;
        private DateTime _lastDataTime = DateTime.Now;
        private DateTime _lastTickTime = DateTime.Now;
        private int _dropCount = 0;
        private int _stallCount = 0;
        private string _lastProblemInfo = "Поток запущен — ожидание первых пакетов...";

        private NumericUpDown _numPort = null!;
        private NumericUpDown _numLimit = null!;
        private ComboBox _cmbServer = null!;
        private Button _btnRestart = null!;
        private Button _btnPause = null!;
        private Label _lblSpeed = null!;
        private Label _lblSession = null!;
        private DoubleBufferedPanel _canvas = null!;
        private Label _lblProblem = null!;
        private System.Windows.Forms.Timer _uiTimer = null!;

        public StreamWatchdogForm(int defaultPort, string serverTitle, string configIniPath, string iniSpeedUrls)
        {
            Text = $"StreamWatchdog — {serverTitle}";
            BackColor = Color.FromArgb(18, 18, 18);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            TopMost = false;
            ClientSize = new Size(784, 342);
            StartPosition = FormStartPosition.CenterParent;

            LoadServerSources(configIniPath, iniSpeedUrls);
            InitializeWatchdogUi(defaultPort);

            _uiTimer = new System.Windows.Forms.Timer { Interval = TickMs };
            _uiTimer.Tick += (_, _) => MonitorLoopTick();
            _uiTimer.Start();

            StartDownloadStream();
        }

        private void LoadServerSources(string configIniPath, string iniSpeedUrls)
        {
            string rawWatchdog = IniHelper.Read(configIniPath, "Watchdog", "StreamUrls", "");
            if (!string.IsNullOrWhiteSpace(rawWatchdog))
            {
                foreach (var entry in rawWatchdog.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string item = entry.Trim();
                    if (string.IsNullOrEmpty(item)) continue;

                    int eq = item.IndexOf('=');
                    string name, finalUrl;
                    if (eq > 0 && !item[..eq].Contains(":"))
                    {
                        name = item[..eq].Trim();
                        finalUrl = item[(eq + 1)..].Trim();
                    }
                    else
                    {
                        finalUrl = item;
                        name = Regex.Replace(finalUrl, @"^https?://([^/]+).*$", "$1", RegexOptions.IgnoreCase);
                    }

                    if (!string.IsNullOrEmpty(finalUrl))
                    {
                        _serverNames.Add(name);
                        _serverUrls.Add(finalUrl);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(iniSpeedUrls))
            {
                foreach (var raw in iniSpeedUrls.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string u = raw.Trim();
                    if (string.IsNullOrEmpty(u) || _serverUrls.Contains(u)) continue;
                    _serverUrls.Add(u);
                    string host = Regex.Replace(u, @"^https?://([^/]+).*$", "$1", RegexOptions.IgnoreCase);
                    _serverNames.Add($"{host} (SpeedTest)");
                }
            }

            if (_serverUrls.Count == 0)
            {
                _serverNames.Add("CacheFly (100 МБ)");
                _serverUrls.Add("https://cachefly.cachefly.net/100mb.test");
            }
        }

        private void InitializeWatchdogUi(int defaultPort)
        {
            var lblPort = new Label { Text = "SOCKS5 Порт:", Location = new Point(12, 13), AutoSize = true };
            _numPort = new NumericUpDown
            {
                Location = new Point(96, 10),
                Width = 62,
                Minimum = 1,
                Maximum = 65535,
                Value = Math.Clamp(defaultPort, 1, 65535),
                BackColor = Color.FromArgb(34, 34, 34),
                ForeColor = Color.FromArgb(0, 255, 136)
            };
            _numPort.ValueChanged += (_, _) =>
            {
                if (_isRunning)
                {
                    lock (_stateLock) _lastProblemInfo = $"Переключение на порт {_numPort.Value}...";
                    StartDownloadStream();
                }
            };

            var lblLimit = new Label { Text = "Лимит (Мбит/с):", Location = new Point(168, 13), AutoSize = true };
            _numLimit = new NumericUpDown
            {
                Location = new Point(268, 10),
                Width = 54,
                Minimum = 1,
                Maximum = 1000,
                Value = 50,
                BackColor = Color.FromArgb(34, 34, 34),
                ForeColor = Color.FromArgb(0, 255, 136)
            };

            var lblSrv = new Label { Text = "Поток:", Location = new Point(332, 13), AutoSize = true };
            _cmbServer = new ComboBox
            {
                Location = new Point(376, 10),
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(34, 34, 34),
                ForeColor = Color.White
            };
            _cmbServer.Items.AddRange(_serverNames.ToArray());
            if (_cmbServer.Items.Count > 0) _cmbServer.SelectedIndex = 0;
            _cmbServer.SelectedIndexChanged += (_, _) => RestartStream();

            _btnRestart = new Button
            {
                Text = "Старт / Сброс",
                Location = new Point(584, 9),
                Size = new Size(105, 25),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(45, 45, 48),
                ForeColor = Color.White
            };
            _btnRestart.Click += (_, _) => RestartStream();

            _btnPause = new Button
            {
                Text = "Пауза",
                Location = new Point(695, 9),
                Size = new Size(77, 25),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(45, 45, 48),
                ForeColor = Color.White
            };
            _btnPause.Click += (_, _) => TogglePause();

            _lblSpeed = new Label
            {
                Text = "Подключение...",
                Location = new Point(12, 42),
                Size = new Size(760, 20),
                Font = new Font("Consolas", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 255, 136),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _lblSession = new Label
            {
                Text = "Сессия: 0.0 сек | 0.00 МБ | Шкала: 5 минут",
                Location = new Point(12, 63),
                Size = new Size(760, 18),
                Font = new Font("Consolas", 9f),
                ForeColor = Color.FromArgb(255, 204, 0),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _canvas = new DoubleBufferedPanel
            {
                Location = new Point(12, 86),
                Size = new Size(760, 220),
                BackColor = Color.FromArgb(26, 26, 26)
            };
            _canvas.Paint += OnCanvasPaint;

            _lblProblem = new Label
            {
                Text = _lastProblemInfo,
                Location = new Point(12, 313),
                Size = new Size(760, 20),
                ForeColor = Color.FromArgb(255, 102, 102),
                TextAlign = ContentAlignment.MiddleCenter
            };

            Controls.AddRange(new Control[]
            {
                lblPort, _numPort, lblLimit, _numLimit, lblSrv, _cmbServer,
                _btnRestart, _btnPause, _lblSpeed, _lblSession, _canvas, _lblProblem
            });

            FormClosing += (_, _) =>
            {
                _uiTimer.Stop();
                _uiTimer.Dispose();
                StopDownloadStream();
            };
        }

        private void StartDownloadStream()
        {
            StopDownloadStream();

            int port = (int)_numPort.Value;
            int idx = Math.Max(0, _cmbServer.SelectedIndex);
            string targetUrl = _serverUrls[idx];

            _streamCts = new CancellationTokenSource();
            var ct = _streamCts.Token;

            Interlocked.Exchange(ref _bytesSinceLastTick, 0);
            lock (_stateLock)
            {
                _sessionBytes = 0;
                _sessionStart = DateTime.Now;
                _lastDataTime = DateTime.Now;
            }

            _ = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        using var client = NativeNetworkTester.CreateSocks5HttpClient(port, Timeout.InfiniteTimeSpan);
                        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        connectCts.CancelAfter(TimeSpan.FromSeconds(5));

                        using var resp = await client.GetAsync(targetUrl, HttpCompletionOption.ResponseHeadersRead, connectCts.Token);
                        resp.EnsureSuccessStatusCode();

                        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                        byte[] buffer = new byte[32768];
                        var rateSw = Stopwatch.StartNew();
                        long windowBytes = 0;

                        while (!ct.IsCancellationRequested)
                        {
                            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            readCts.CancelAfter(StallTimeoutMs);

                            int read = await stream.ReadAsync(buffer, 0, buffer.Length, readCts.Token);
                            if (read <= 0) break;

                            Interlocked.Add(ref _bytesSinceLastTick, read);
                            lock (_stateLock) _lastDataTime = DateTime.Now;
                            windowBytes += read;

                            double limMbps = (double)_numLimit.Value;
                            double maxBytesPerSec = (limMbps * 1_000_000.0) / 8.0;
                            double expectedSec = windowBytes / maxBytesPerSec;
                            double actualSec = rateSw.Elapsed.TotalSeconds;

                            if (expectedSec > actualSec)
                            {
                                int delayMs = (int)((expectedSec - actualSec) * 1000);
                                if (delayMs > 0) await Task.Delay(delayMs, ct);
                            }

                            if (rateSw.ElapsedMilliseconds >= 1000)
                            {
                                rateSw.Restart();
                                windowBytes = 0;
                            }
                        }

                        if (!ct.IsCancellationRequested)
                        {
                            lock (_stateLock)
                            {
                                double durSec = Math.Round((DateTime.Now - _sessionStart).TotalSeconds, 1);
                                double mb = Math.Round(_sessionBytes / 1048576.0, 2);
                                if (durSec > 1.0 && _sessionBytes > 0)
                                {
                                    _dropCount++;
                                    _events.Add((_history.Count + 1, "DROP"));
                                    _lastProblemInfo = $"[{DateTime.Now:HH:mm:ss}] Поток завершён/сменён — сессия {durSec:F1} сек ({mb:F2} МБ), переподключение...";
                                }
                                _sessionBytes = 0;
                                _sessionStart = DateTime.Now;
                            }
                            await Task.Delay(150, ct);
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested) break;
                        lock (_stateLock)
                        {
                            double durSec = Math.Round((DateTime.Now - _sessionStart).TotalSeconds, 1);
                            double mb = Math.Round(_sessionBytes / 1048576.0, 2);
                            if (durSec > 1.0 && _sessionBytes > 0)
                            {
                                _dropCount++;
                                _events.Add((_history.Count + 1, "DROP"));
                                string reason = ex is OperationCanceledException ? "Фриз > 2.5с / смена VPN" : ex.GetType().Name;
                                _lastProblemInfo = $"[{DateTime.Now:HH:mm:ss}] {reason} — сессия {durSec:F1} сек ({mb:F2} МБ), переподключение...";
                            }
                            else
                            {
                                string shortErr = ex is OperationCanceledException
                                    ? "Таймаут подключения (5с)"
                                    : (ex.InnerException?.Message ?? ex.Message);
                                if (shortErr.Length > 70) shortErr = shortErr[..70] + "...";
                                _lastProblemInfo = $"127.0.0.1:{port} ({shortErr}) — повтор...";
                            }
                            _sessionBytes = 0;
                            _sessionStart = DateTime.Now;
                        }
                        try { await Task.Delay(250, ct); } catch { break; }
                    }
                }
            }, ct);
        }

        private void StopDownloadStream()
        {
            if (_streamCts != null)
            {
                try { _streamCts.Cancel(); _streamCts.Dispose(); } catch { }
                _streamCts = null;
            }
        }

        private void RestartStream()
        {
            lock (_stateLock)
            {
                _history.Clear();
                _events.Clear();
                _totalBytes = 0;
                _dropCount = 0;
                _stallCount = 0;
                _smoothMbps = 0f;
                _lastProblemInfo = "Перезапуск потока...";
            }
            _isRunning = true;
            _btnPause.Text = "Пауза";
            StartDownloadStream();
        }

        private void TogglePause()
        {
            _isRunning = !_isRunning;
            if (!_isRunning)
            {
                StopDownloadStream();
                lock (_stateLock)
                {
                    _smoothMbps = 0f;
                    _lastProblemInfo = "Тест на паузе";
                }
                _btnPause.Text = "Старт";
            }
            else
            {
                _btnPause.Text = "Пауза";
                lock (_stateLock) _lastProblemInfo = "Возобновление потока...";
                StartDownloadStream();
            }
        }

        private void MonitorLoopTick()
        {
            var now = DateTime.Now;
            double dt = (now - _lastTickTime).TotalSeconds;
            if (dt <= 0.01) return;
            _lastTickTime = now;

            if (!_isRunning)
            {
                _canvas.Invalidate();
                return;
            }

            long deltaBytes = Interlocked.Exchange(ref _bytesSinceLastTick, 0);
            bool needRestart = false;

            string speedText, sessionText, problemText;

            lock (_stateLock)
            {
                if (deltaBytes > 0)
                {
                    _lastProblemInfo = $"Поток стабилен (127.0.0.1:{_numPort.Value})";
                }
                else if ((now - _lastDataTime).TotalMilliseconds > StallTimeoutMs && _sessionBytes > 0)
                {
                    double durSec = Math.Round((now - _sessionStart).TotalSeconds, 1);
                    double mb = Math.Round(_sessionBytes / 1048576.0, 2);
                    _stallCount++;
                    _events.Add((_history.Count + 1, "STALL"));
                    _lastProblemInfo = $"[{now:HH:mm:ss}] Фриз потока > 2.5с — завис через {durSec:F1} сек ({mb:F2} МБ)";
                    needRestart = true;
                }

                if (!needRestart)
                {
                    double rawBps = deltaBytes / dt;
                    float instantMbps = (float)((rawBps * 8.0) / 1_000_000.0);
                    _smoothMbps = (_smoothMbps * 0.65f) + (instantMbps * 0.35f);

                    _totalBytes += deltaBytes;
                    _sessionBytes += deltaBytes;

                    _history.Add(_smoothMbps);
                    if (_history.Count > MaxPoints)
                    {
                        _history.RemoveAt(0);
                        for (int i = _events.Count - 1; i >= 0; i--)
                        {
                            int newIdx = _events[i].idx - 1;
                            if (newIdx < 1) _events.RemoveAt(i);
                            else _events[i] = (newIdx, _events[i].type);
                        }
                    }
                }

                double sessSec = (now - _sessionStart).TotalSeconds;
                speedText = $"Скорость: {_smoothMbps:F2} Мбит/с | Всего: {_totalBytes / 1048576.0:F1} МБ | Обрывов: {_dropCount} | Фризов: {_stallCount}";
                sessionText = $"Непрерывная сессия: {sessSec:F1} сек ({_sessionBytes / 1048576.0:F2} МБ) | Шкала: 5 минут";
                problemText = _lastProblemInfo;
            }

            if (needRestart)
            {
                StartDownloadStream();
                return;
            }

            _lblSpeed.Text = speedText;
            _lblSession.Text = sessionText;
            _lblProblem.Text = problemText;
            _canvas.Invalidate();
        }

        private void OnCanvasPaint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = _canvas.Width;
            int h = _canvas.Height;

            using (var penGrid = new Pen(Color.FromArgb(34, 255, 255, 255), 1f))
            {
                for (int i = 1; i <= 5; i++)
                {
                    float gy = h - (i * 10f / MaxGraphMbps) * h;
                    g.DrawLine(penGrid, 0, gy, w, gy);
                }
                for (int i = 1; i <= 4; i++)
                {
                    float gx = (i * 300f / (MaxPoints - 1)) * w;
                    g.DrawLine(penGrid, gx, 0, gx, h);
                }
            }

            float lim = (float)_numLimit.Value;
            if (lim <= 0) lim = 50f;
            float limitY = h - Math.Min(lim / MaxGraphMbps, 1.0f) * h;
            using (var penLimit = new Pen(Color.FromArgb(136, 255, 68, 68), 1.2f))
            {
                g.DrawLine(penLimit, 0, limitY, w, limitY);
            }

            float stepX = (float)w / (MaxPoints - 1);

            float[] histCopy;
            List<(int idx, string type)> eventsCopy;
            lock (_stateLock)
            {
                histCopy = _history.ToArray();
                eventsCopy = new List<(int idx, string type)>(_events);
            }

            if (eventsCopy.Count > 0)
            {
                using var penDrop = new Pen(Color.FromArgb(220, 255, 34, 34), 2.0f);
                using var penStall = new Pen(Color.FromArgb(220, 255, 187, 0), 2.0f);
                foreach (var ev in eventsCopy)
                {
                    float dx = (ev.idx - 1) * stepX;
                    g.DrawLine(ev.type == "STALL" ? penStall : penDrop, dx, 0, dx, h);
                }
            }

            if (histCopy.Length > 1)
            {
                using var penLine = new Pen(Color.FromArgb(255, 0, 255, 136), 1.6f);
                using var brushFill = new SolidBrush(Color.FromArgb(51, 0, 255, 136));

                var pts = new PointF[histCopy.Length + 2];
                pts[0] = new PointF(0, h);
                for (int i = 0; i < histCopy.Length; i++)
                {
                    float x = i * stepX;
                    float y = h - Math.Min(histCopy[i] / MaxGraphMbps, 1.0f) * (h - 6);
                    pts[i + 1] = new PointF(x, y);
                }
                pts[^1] = new PointF((histCopy.Length - 1) * stepX, h);

                g.FillPolygon(brushFill, pts);

                var linePts = new PointF[histCopy.Length];
                Array.Copy(pts, 1, linePts, 0, histCopy.Length);
                g.DrawLines(penLine, linePts);
            }
        }

        private class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }
    }
}