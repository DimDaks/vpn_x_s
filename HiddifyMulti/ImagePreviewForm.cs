using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class ImagePreviewForm : Form
    {
        private readonly int _fixedSocksPort;
        private readonly string _serverName;
        private readonly string _configIniPath;
        private readonly Func<CancellationToken, Task<byte[]>>? _customDownloader;
        private CancellationTokenSource? _cts;

        private ComboBox _cmbUrl = null!;
        private Button _btnLoad = null!;
        private PictureBox _picBox = null!;
        private Label _lblInfo = null!;

        private readonly List<(string Name, string Url)> _presets = new();
        public bool? LastDownloadSuccess { get; private set; }

        public ImagePreviewForm(
            int socksPort,
            string serverName,
            string configIniPath,
            Func<string, CancellationToken, Task<byte[]>>? tempPortDownloader = null)
        {
            _fixedSocksPort = socksPort;
            _serverName = serverName;
            _configIniPath = configIniPath;

            if (tempPortDownloader != null)
                _customDownloader = ct => tempPortDownloader(ExtractSelectedUrl(), ct);

            string portTitle = tempPortDownloader != null ? "Временный порт" : $"SOCKS5: {_fixedSocksPort}";
            Text = $"🖼 Проверка загрузки картинки ({portTitle}) — {_serverName}";
            Size = new Size(760, 560);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(520, 400);
            Font = new Font("Segoe UI", 9f);

            LoadPresetsFromIni();
            InitializeComponents();

            Shown += async (_, _) => await LoadImageAsync();
            FormClosing += (_, _) =>
            {
                _cts?.Cancel();
                _picBox.Image?.Dispose();
            };
        }

        private void LoadPresetsFromIni()
        {
            const string defUrls =
                "Picsum Photo (800x500)=https://picsum.photos/800/500|" +
                "HTTPBin PNG=https://httpbin.org/image/png|" +
                "HTTPBin JPEG=https://httpbin.org/image/jpeg|" +
                "Яндекс Лого (РФ)=https://yastatic.net/s3/home-static/_/37/37a02b5dc7a5bffebac5bf3f55ae984d.png|" +
                "VK Иконка (РФ)=https://vk.com/images/icons/pwa/apple/default.png";

            string raw = IniHelper.Read(_configIniPath, "ImageCheck", "Urls", "").Trim();
            if (string.IsNullOrEmpty(raw) || raw.Contains("webpweb") || raw.StartsWith("+"))
            {
                raw = defUrls;
                IniHelper.Write(_configIniPath, "ImageCheck", "Urls", raw);
            }

            foreach (var entry in raw.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                string item = entry.Trim();
                if (string.IsNullOrEmpty(item)) continue;

                int eq = item.IndexOf('=');
                if (eq > 0 && !item[..eq].Contains(':'))
                {
                    string name = item[..eq].Trim();
                    string url = item[(eq + 1)..].Trim();
                    if (!string.IsNullOrEmpty(url))
                        _presets.Add((name, url));
                }
                else
                {
                    string host = Uri.TryCreate(item, UriKind.Absolute, out var uObj) ? uObj.Host : item;
                    _presets.Add((host, item));
                }
            }

            if (_presets.Count == 0)
                _presets.Add(("Picsum 800x500", "https://picsum.photos/800/500"));
        }

        private void InitializeComponents()
        {
            var lblUrl = new Label { Text = "Источник:", Location = new Point(12, 15), AutoSize = true };

            _cmbUrl = new ComboBox
            {
                Location = new Point(78, 11),
                Size = new Size(510, 25),
                DropDownStyle = ComboBoxStyle.DropDown,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            foreach (var p in _presets)
                _cmbUrl.Items.Add($"{p.Name} | {p.Url}");
            _cmbUrl.SelectedIndex = 0;

            _btnLoad = new Button
            {
                Text = "🔄 Скачать заново",
                Location = new Point(602, 10),
                Size = new Size(130, 27),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnLoad.Click += async (_, _) => await LoadImageAsync();

            _picBox = new PictureBox
            {
                Location = new Point(12, 46),
                Size = new Size(720, 435),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(28, 30, 34),
                SizeMode = PictureBoxSizeMode.Zoom,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblInfo = new Label
            {
                Text = "Ожидание загрузки...",
                Location = new Point(12, 490),
                Size = new Size(720, 22),
                ForeColor = Color.DimGray,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            Controls.AddRange(new Control[] { lblUrl, _cmbUrl, _btnLoad, _picBox, _lblInfo });
        }

        private string ExtractSelectedUrl()
        {
            string raw = _cmbUrl.Text.Trim();
            int pipeIdx = raw.LastIndexOf('|');
            if (pipeIdx >= 0)
                raw = raw[(pipeIdx + 1)..].Trim();
            return raw;
        }

        private async Task LoadImageAsync()
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var ct = _cts.Token;

            string targetUrl = ExtractSelectedUrl();
            if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out _))
            {
                _lblInfo.ForeColor = Color.Firebrick;
                _lblInfo.Text = "Ошибка: некорректный URL картинки.";
                return;
            }

            _btnLoad.Enabled = false;
            _lblInfo.ForeColor = Color.SteelBlue;
            _lblInfo.Text = _customDownloader != null
                ? "⏳ Поднятие временного порта и скачивание (без кэша)..."
                : $"⏳ Скачивание через 127.0.0.1:{_fixedSocksPort} (без кэша)...";

            const string ruFallbackUrl = "https://vk.com/images/icons/pwa/apple/default.png";

            var sw = Stopwatch.StartNew();
            try
            {
                byte[] imgBytes;
                if (_customDownloader != null)
                {
                    imgBytes = await _customDownloader(ct);
                }
                else
                {
                    var (st, data) = await DownloadDualImageCheckAsync(_fixedSocksPort, targetUrl, ruFallbackUrl, 6000, ct);
                    if (st == 0 || data.Length == 0)
                        throw new InvalidOperationException("Не удалось скачать ни зарубежную, ни российскую картинку.");
                    imgBytes = data;
                }

                sw.Stop();

                using var ms = new MemoryStream(imgBytes);
                using var tempImg = Image.FromStream(ms);
                var clonedBmp = new Bitmap(tempImg);

                var oldImg = _picBox.Image;
                _picBox.Image = clonedBmp;
                oldImg?.Dispose();

                LastDownloadSuccess = true;
                double kb = imgBytes.Length / 1024.0;
                _lblInfo.ForeColor = Color.ForestGreen;
                _lblInfo.Text = $"✔ Загружено в память за {sw.ElapsedMilliseconds} мс | Размер: {kb:F1} КБ ({clonedBmp.Width}×{clonedBmp.Height} px) | Временный порт закрыт";
            }
            catch (Exception ex)
            {
                sw.Stop();
                LastDownloadSuccess = false;
                _lblInfo.ForeColor = Color.Firebrick;
                string err = ex.InnerException?.Message ?? ex.Message;
                _lblInfo.Text = $"❌ Ошибка загрузки ({sw.ElapsedMilliseconds} мс): {err}";
            }
            finally
            {
                _btnLoad.Enabled = true;
            }
        }

        public static async Task<byte[]> DownloadImageBytesNoCacheAsync(int socksPort, string targetUrl, int timeoutMs, CancellationToken ct)
        {
            using var client = NativeNetworkTester.CreateSocks5HttpClient(socksPort, TimeSpan.FromMilliseconds(timeoutMs));
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MustRevalidate = true
            };
            client.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");

            using var resp = await client.GetAsync(targetUrl, HttpCompletionOption.ResponseContentRead, ct);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct);
        }

        public static async Task<(int Status, byte[] Bytes)> DownloadDualImageCheckAsync(
            int socksPort, string foreignUrl, string ruUrl, int timeoutMs, CancellationToken ct)
        {
            using var dualCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dualCts.CancelAfter(timeoutMs);
            var token = dualCts.Token;

            using var client = NativeNetworkTester.CreateSocks5HttpClient(socksPort, TimeSpan.FromMilliseconds(timeoutMs));
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MustRevalidate = true
            };
            client.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");

            async Task<byte[]?> FetchOneAsync(string u)
            {
                try
                {
                    using var resp = await client.GetAsync(u, HttpCompletionOption.ResponseContentRead, token);
                    resp.EnsureSuccessStatusCode();
                    byte[] data = await resp.Content.ReadAsByteArrayAsync(token);
                    if (data.Length < 128) return null;
                    using var ms = new MemoryStream(data);
                    using var img = Image.FromStream(ms);
                    return data;
                }
                catch
                {
                    return null;
                }
            }

            var tForeign = FetchOneAsync(foreignUrl);
            var tRu = FetchOneAsync(ruUrl);

            // Если зарубежная картинка скачалась первой — сразу возвращаем статус 1 (Мир), не дожидаясь РФ
            var firstDone = await Task.WhenAny(tForeign, tRu);
            if (firstDone == tForeign)
            {
                var fBytes = await tForeign;
                if (fBytes != null)
                {
                    dualCts.Cancel();
                    return (1, fBytes);
                }
                var rBytes = await tRu;
                if (rBytes != null) return (2, rBytes);
                return (0, Array.Empty<byte>());
            }
            else
            {
                var rBytes = await tRu;
                var fBytes = await tForeign;
                if (fBytes != null) return (1, fBytes);
                if (rBytes != null) return (2, rBytes);
                return (0, Array.Empty<byte>());
            }
        }
    }
}
