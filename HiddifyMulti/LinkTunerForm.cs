using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class LinkTunerForm : Form
    {
        private readonly List<ServerNode> _selectedSrvs;
        private readonly bool _isMulti;

        private CheckBox _chkXhttp = null!;
        private CheckBox _chkFp = null!;
        private CheckBox _chkAlpn = null!;
        private CheckBox _chkFrag = null!;
        private CheckBox _chkMtu1400 = null!;
        private CheckBox _chkMtu1280 = null!;
        private CheckBox _chkIns = null!;
        private CheckBox _chkClean = null!;
        private TextBox? _edtUri;

        public bool IsCopyMode { get; private set; }
        public List<(ServerNode Server, string NewUri)> Results { get; } = new();

        public LinkTunerForm(List<ServerNode> selectedSrvs)
        {
            if (selectedSrvs == null || selectedSrvs.Count == 0)
                throw new ArgumentException("Список выбранных серверов пуст.", nameof(selectedSrvs));

            _selectedSrvs = selectedSrvs;
            _isMulti = _selectedSrvs.Count > 1;
            var firstSrv = _selectedSrvs[0];

            Text = _isMulti
                ? $"🛠 Массовое улучшение ссылок — выбрано: {_selectedSrvs.Count}"
                : $"🛠 Улучшить / Редактировать ссылку — №{firstSrv.Id}";
            Size = new Size(655, _isMulti ? 265 : 440);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents(firstSrv);
        }

        private void InitializeComponents(ServerNode firstSrv)
        {
            var gb = new GroupBox
            {
                Text = _isMulti
                    ? "Массовые улучшения (☑ включить для всех | ☐ удалить у всех | ▣ не менять)"
                    : "Быстрые улучшения (меняют ссылку в реальном времени)",
                Location = new Point(12, 10),
                Size = new Size(615, 145)
            };

            CheckBox MakeChk(string text, int x, int y) => new CheckBox
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                ThreeState = _isMulti,
                CheckState = _isMulti ? CheckState.Indeterminate : CheckState.Unchecked
            };

            _chkXhttp   = MakeChk("⚡ Ускорить XHTTP (xmux 8-16 + xPaddingBytes)", 14, 24);
            _chkFp      = MakeChk("🎭 Маскировка TLS-отпечатка (fp=chrome)", 14, 52);
            _chkAlpn    = MakeChk("🌐 Добавить ALPN (h2,http/1.1)", 14, 80);
            _chkFrag    = MakeChk("🛡 Фрагментация пакетов (packetEncoding=xudp)", 14, 108);

            _chkMtu1400 = MakeChk("📦 Установить MTU = 1400 (стандарт для TUN / Wi-Fi)", 320, 24);
            _chkMtu1280 = MakeChk("📱 Установить MTU = 1280 (для мобильного интернета)", 320, 52);
            _chkIns     = MakeChk("🔓 Разрешить self-signed TLS (allowInsecure=1)", 320, 80);
            _chkClean   = MakeChk("🧹 Очистить лишние пробелы и переносы", 320, 108);

            gb.Controls.AddRange(new Control[]
            {
                _chkXhttp, _chkFp, _chkAlpn, _chkFrag,
                _chkMtu1400, _chkMtu1280, _chkIns, _chkClean
            });
            Controls.Add(gb);

            if (!_isMulti)
            {
                var lbl = new Label
                {
                    Text = "Ссылка конфигурации (можно редактировать вручную):",
                    Location = new Point(12, 162),
                    AutoSize = true
                };

                _edtUri = new TextBox
                {
                    Text = firstSrv.Uri,
                    Location = new Point(12, 184),
                    Size = new Size(615, 165),
                    Multiline = true,
                    ScrollBars = ScrollBars.Vertical,
                    Font = new Font("Consolas", 9f)
                };

                if (Regex.IsMatch(firstSrv.Uri, @"[?&]fp=chrome", RegexOptions.IgnoreCase)) _chkFp.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&]alpn=", RegexOptions.IgnoreCase)) _chkAlpn.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&]mtu=1400", RegexOptions.IgnoreCase)) _chkMtu1400.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&]mtu=1280", RegexOptions.IgnoreCase)) _chkMtu1280.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&](insecure|allowInsecure)=1", RegexOptions.IgnoreCase)) _chkIns.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&]packetEncoding=xudp", RegexOptions.IgnoreCase)) _chkFrag.Checked = true;
                if (Regex.IsMatch(firstSrv.Uri, @"[?&]extra=", RegexOptions.IgnoreCase) && !ProxyUriParser.UrlDecode(firstSrv.Uri).Contains("\"1-1\""))
                    _chkXhttp.Checked = true;

                EventHandler onChk = (sender, _) =>
                {
                    if (sender == _chkMtu1400 && _chkMtu1400.Checked) _chkMtu1280.Checked = false;
                    else if (sender == _chkMtu1280 && _chkMtu1280.Checked) _chkMtu1400.Checked = false;
                    _edtUri.Text = TransformUri(_edtUri.Text);
                };

                foreach (var c in new[] { _chkXhttp, _chkFp, _chkAlpn, _chkFrag, _chkMtu1400, _chkMtu1280, _chkIns, _chkClean })
                    c.CheckStateChanged += onChk;

                var btnSaveCur  = new Button { Text = "💾 Сохранить в текущую", Location = new Point(12, 360), Size = new Size(185, 30) };
                var btnSaveCopy = new Button { Text = "➕ Сохранить как копию", Location = new Point(205, 360), Size = new Size(185, 30) };
                var btnReset    = new Button { Text = "↩ Сбросить", Location = new Point(398, 360), Size = new Size(110, 30) };
                var btnCancel   = new Button { Text = "Отмена", Location = new Point(516, 360), Size = new Size(111, 30) };

                btnReset.Click += (_, _) => _edtUri.Text = firstSrv.Uri;
                btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

                btnSaveCur.Click += (_, _) => ConfirmSingle(firstSrv, isCopy: false);
                btnSaveCopy.Click += (_, _) => ConfirmSingle(firstSrv, isCopy: true);

                Controls.AddRange(new Control[] { lbl, _edtUri, btnSaveCur, btnSaveCopy, btnReset, btnCancel });
            }
            else
            {
                var lblHint = new Label
                {
                    Text = "Подсказка: галочки в сером (неопределённом) состоянии не изменят соответствующие параметры у выбранных серверов.",
                    Location = new Point(12, 162),
                    Size = new Size(615, 22),
                    ForeColor = Color.Gray
                };

                EventHandler onChkMulti = (sender, _) =>
                {
                    if (sender == _chkMtu1400 && _chkMtu1400.Checked) _chkMtu1280.Checked = false;
                    else if (sender == _chkMtu1280 && _chkMtu1280.Checked) _chkMtu1400.Checked = false;
                };
                _chkMtu1400.CheckStateChanged += onChkMulti;
                _chkMtu1280.CheckStateChanged += onChkMulti;

                var btnApplyAll = new Button { Text = $"💾 Применить ко всем ({_selectedSrvs.Count} шт.)", Location = new Point(12, 190), Size = new Size(240, 30) };
                var btnCopyAll  = new Button { Text = "➕ Создать копии с тюнингом", Location = new Point(260, 190), Size = new Size(220, 30) };
                var btnCancel   = new Button { Text = "Отмена", Location = new Point(488, 190), Size = new Size(139, 30) };

                btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
                btnApplyAll.Click += (_, _) => ConfirmMulti(isCopy: false);
                btnCopyAll.Click += (_, _) => ConfirmMulti(isCopy: true);

                Controls.AddRange(new Control[] { lblHint, btnApplyAll, btnCopyAll, btnCancel });
            }
        }

        private string TransformUri(string baseUri)
        {
            string u = baseUri.Trim();
            if (_chkClean.CheckState == CheckState.Checked)
                u = Regex.Replace(u, @"[\r\n\t\s]+", "");

            if (_chkXhttp.CheckState == CheckState.Checked)
                u = ProxyUriParser.InjectXhttpExtra(u);
            else if (_chkXhttp.CheckState == CheckState.Unchecked && _isMulti)
                u = ProxyUriParser.SetOrRemoveUriParam(u, "extra", "");

            if (_chkFp.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "fp", "chrome");
            else if (_chkFp.CheckState == CheckState.Unchecked) u = ProxyUriParser.SetOrRemoveUriParam(u, "fp", "");

            if (_chkAlpn.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "alpn", "h2,http/1.1");
            else if (_chkAlpn.CheckState == CheckState.Unchecked) u = ProxyUriParser.SetOrRemoveUriParam(u, "alpn", "");

            if (_chkFrag.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "packetEncoding", "xudp");
            else if (_chkFrag.CheckState == CheckState.Unchecked) u = ProxyUriParser.SetOrRemoveUriParam(u, "packetEncoding", "");

            if (_chkIns.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "allowInsecure", "1");
            else if (_chkIns.CheckState == CheckState.Unchecked) u = ProxyUriParser.SetOrRemoveUriParam(u, "allowInsecure", "");

            if (_chkMtu1400.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "mtu", "1400");
            else if (_chkMtu1280.CheckState == CheckState.Checked) u = ProxyUriParser.SetOrRemoveUriParam(u, "mtu", "1280");
            else if (_chkMtu1400.CheckState == CheckState.Unchecked && _chkMtu1280.CheckState == CheckState.Unchecked)
                u = ProxyUriParser.SetOrRemoveUriParam(u, "mtu", "");

            return u;
        }

        private void ConfirmSingle(ServerNode srv, bool isCopy)
        {
            string newUri = ProxyUriParser.CleanUri(_edtUri?.Text ?? "");
            if (!Regex.IsMatch(newUri, @"^(vless|vmess|trojan|ss|ssr|hy2|hysteria2|tuic|wireguard)://", RegexOptions.IgnoreCase))
            {
                MessageBox.Show(this, "Некорректный формат ссылки!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            IsCopyMode = isCopy;
            Results.Clear();
            Results.Add((srv, newUri));
            DialogResult = DialogResult.OK;
            Close();
        }

        private void ConfirmMulti(bool isCopy)
        {
            IsCopyMode = isCopy;
            Results.Clear();

            foreach (var s in _selectedSrvs)
            {
                string newUri = ProxyUriParser.CleanUri(TransformUri(s.Uri));
                if (string.IsNullOrEmpty(newUri)) continue;
                if (!isCopy && newUri == s.Uri) continue;
                Results.Add((s, newUri));
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
