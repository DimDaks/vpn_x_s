using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class ServerEditorForm : Form
    {
        private readonly ServerNode _server;
        private string _proto;
        private readonly bool _isNew;

        // Левая колонка: Основные + Транспорт
        private ComboBox _cmbProto = null!;
        private ComboBox _cmbCore = null!;
        private TextBox _txtName = null!;
        private TextBox _txtAddr = null!;
        private NumericUpDown _numPort = null!;
        private TextBox _txtCred = null!;
        private Button _btnGenUuid = null!;
        private ComboBox _cmbFlow = null!;
        private TextBox _txtEnc = null!;

        private ComboBox _cmbNet = null!;
        private ComboBox _cmbMode = null!;
        private TextBox _txtHost = null!;
        private TextBox _txtPath = null!;
        private TextBox _txtExtra = null!;
        private Button _btnGenExtra = null!;

        // Правая колонка: TLS / Reality + Доп. параметры
        private ComboBox _cmbSec = null!;
        private TextBox _txtSni = null!;
        private ComboBox _cmbFp = null!;
        private TextBox _txtAlpn = null!;
        private TextBox _txtPbk = null!;
        private TextBox _txtSid = null!;
        private TextBox _txtSpx = null!;
        private TextBox _txtMldsa = null!;
        private TextBox _txtPcs = null!;
        private TextBox _txtVcn = null!;
        private ComboBox _cmbPacketEnc = null!;
        private NumericUpDown _numMtu = null!;
        private CheckBox _chkInsecure = null!;

        // Третья колонка: Обход DPI (Фрагментация), Mux и TCP Brutal
        private CheckBox _chkTlsFrag = null!;
        private TextBox _txtFragLen = null!;
        private TextBox _txtFragInt = null!;
        private CheckBox _chkRecFrag = null!;
        private ComboBox _cmbMux = null!;
        private NumericUpDown _numMuxStreams = null!;
        private CheckBox _chkBrutal = null!;
        private NumericUpDown _numBrutalSpeed = null!;
        private CheckBox _chkEch = null!;
        private TextBox _txtEchConfig = null!;

        public string ResultUri { get; private set; } = "";
        public bool IsCopyMode { get; private set; }

        public ServerEditorForm(ServerNode server, bool isNew = false)
        {
            _server = server;
            _isNew = isNew;
            var m = Regex.Match(server.Uri.Trim(), @"^([a-zA-Z0-9]+)://");
            _proto = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "vless";
            if (_proto == "hysteria2") _proto = "hy2";

            Text = _isNew
                ? "➕ Новый сервер — ручная настройка"
                : $"✏ Редактор конфигурации ({_proto.ToUpperInvariant()}) — №{_server.Id}";
            Size = new Size(1185, 545);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents();
            LoadFromServer();
        }

        private void InitializeComponents()
        {
            // ================= ЛЕВАЯ КОЛОНКА (X: 14..420) =================
            int yL = 12;
            int lblLX = 14, lblLW = 145, inpLX = 165, inpLW = 250;

            void AddLblL(string text, int top)
            {
                Controls.Add(new Label { Text = text, Location = new Point(lblLX, top + 3), Width = lblLW });
            }

            var hdrMain = new Label
            {
                Text = "Основные параметры",
                Location = new Point(lblLX, yL),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 215),
                AutoSize = true
            };
            Controls.Add(hdrMain);
            yL += 24;

            if (_isNew)
            {
                AddLblL("Протокол:", yL);
                _cmbProto = new ComboBox { Location = new Point(inpLX, yL), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
                _cmbProto.Items.AddRange(new object[] { "vless", "trojan", "vmess", "ss", "hy2" });
                _cmbProto.SelectedItem = _proto;
                _cmbProto.SelectedIndexChanged += (_, _) =>
                {
                    _proto = _cmbProto.SelectedItem?.ToString() ?? "vless";
                    _cmbFlow.Enabled = (_proto == "vless");
                    _cmbPacketEnc.Enabled = (_proto == "vless");
                };
                Controls.Add(_cmbProto);
                yL += 28;
            }

            AddLblL("Тип ядра:", yL);
            _cmbCore = new ComboBox { Location = new Point(inpLX, yL), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbCore.Items.AddRange(new object[] { "Авто", "xray", "sing-box" });
            _cmbCore.SelectedIndex = 0;
            Controls.Add(_cmbCore);
            yL += 28;

            AddLblL("Псевдоним (remarks):", yL);
            _txtName = new TextBox { Location = new Point(inpLX, yL), Width = inpLW };
            Controls.Add(_txtName);
            yL += 28;

            AddLblL("Адрес (Address):", yL);
            _txtAddr = new TextBox { Location = new Point(inpLX, yL), Width = inpLW };
            Controls.Add(_txtAddr);
            yL += 28;

            AddLblL("Порт (Port):", yL);
            _numPort = new NumericUpDown { Location = new Point(inpLX, yL), Width = 95, Minimum = 1, Maximum = 65535, Value = 443 };
            Controls.Add(_numPort);
            yL += 28;

            string credLabel = (_proto is "vless" or "vmess") ? "UUID (id):" : "Пароль / Ключ:";
            AddLblL(credLabel, yL);
            _txtCred = new TextBox
            {
                Location = new Point(inpLX, yL),
                Width = (_proto is "vless" or "vmess") ? 172 : inpLW,
                Font = new Font("Consolas", 8.5f)
            };
            Controls.Add(_txtCred);

            if (_proto is "vless" or "vmess")
            {
                _btnGenUuid = new Button { Text = "Генер.", Location = new Point(inpLX + 176, yL - 1), Size = new Size(74, 24) };
                _btnGenUuid.Click += (_, _) => _txtCred.Text = Guid.NewGuid().ToString();
                Controls.Add(_btnGenUuid);
            }
            yL += 28;

            AddLblL("Поток (Flow):", yL);
            _cmbFlow = new ComboBox { Location = new Point(inpLX, yL), Width = inpLW, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbFlow.Items.AddRange(new object[] { "", "xtls-rprx-vision", "xtls-rprx-vision-udp443" });
            _cmbFlow.Enabled = (_proto == "vless");
            Controls.Add(_cmbFlow);
            yL += 28;

            AddLblL("Шифрование / Метод:", yL);
            _txtEnc = new TextBox { Location = new Point(inpLX, yL), Width = inpLW, Text = "none" };
            Controls.Add(_txtEnc);
            yL += 34;

            // --- ТРАНСПОРТ ---
            var hdrTr = new Label
            {
                Text = "Транспорт",
                Location = new Point(lblLX, yL),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 215),
                AutoSize = true
            };
            Controls.Add(hdrTr);
            yL += 24;

            AddLblL("Сеть (network):", yL);
            _cmbNet = new ComboBox { Location = new Point(inpLX, yL), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbNet.Items.AddRange(new object[] { "tcp", "raw", "xhttp", "ws", "grpc", "httpupgrade", "http" });
            Controls.Add(_cmbNet);
            yL += 28;

            AddLblL("Режим (mode):", yL);
            _cmbMode = new ComboBox { Location = new Point(inpLX, yL), Width = 140, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbMode.Items.AddRange(new object[] { "", "auto", "packet-up", "stream-one", "stream-up", "gun", "multi", "none" });
            Controls.Add(_cmbMode);
            yL += 28;

            AddLblL("Заголовок Host:", yL);
            _txtHost = new TextBox { Location = new Point(inpLX, yL), Width = inpLW };
            Controls.Add(_txtHost);
            yL += 28;

            AddLblL("Путь / ServiceName:", yL);
            _txtPath = new TextBox { Location = new Point(inpLX, yL), Width = inpLW };
            Controls.Add(_txtPath);
            yL += 28;

            AddLblL("Extra (JSON XHTTP):", yL);
            _txtExtra = new TextBox { Location = new Point(inpLX, yL), Width = 192, Font = new Font("Consolas", 8f) };
            _btnGenExtra = new Button { Text = "Авто", Location = new Point(inpLX + 196, yL - 1), Size = new Size(54, 24) };
            _btnGenExtra.Click += (_, _) =>
            {
                _txtExtra.Text = "{\"xPaddingBytes\":\"100-1000\",\"xmux\":{\"maxConcurrency\":\"8-16\",\"hMaxRequestTimes\":\"2000-4000\",\"hMaxReusableSecs\":\"3600-7200\"}}";
            };
            Controls.Add(_txtExtra);
            Controls.Add(_btnGenExtra);

            // ================= ПРАВАЯ КОЛОНКА (X: 438..840) =================
            int yR = 12;
            int lblRX = 438, lblRW = 155, inpRX = 598, inpRW = 240;

            void AddLblR(string text, int top)
            {
                Controls.Add(new Label { Text = text, Location = new Point(lblRX, top + 3), Width = lblRW });
            }

            var hdrSec = new Label
            {
                Text = "Безопасность (TLS / Reality) и Тюнинг",
                Location = new Point(lblRX, yR),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 215),
                AutoSize = true
            };
            Controls.Add(hdrSec);
            yR += 24;

            AddLblR("Безопасность (TLS):", yR);
            _cmbSec = new ComboBox { Location = new Point(inpRX, yR), Width = 135, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbSec.Items.AddRange(new object[] { "none", "tls", "reality" });
            _cmbSec.SelectedIndexChanged += (_, _) => UpdateSecurityFieldsState();
            Controls.Add(_cmbSec);
            yR += 28;

            AddLblR("SNI (Server Name):", yR);
            _txtSni = new TextBox { Location = new Point(inpRX, yR), Width = inpRW };
            Controls.Add(_txtSni);
            yR += 28;

            AddLblR("Отпечаток (Fingerprint):", yR);
            _cmbFp = new ComboBox { Location = new Point(inpRX, yR), Width = 135, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbFp.Items.AddRange(new object[] { "", "chrome", "firefox", "safari", "ios", "android", "edge", "random", "randomized" });
            Controls.Add(_cmbFp);
            yR += 28;

            AddLblR("ALPN:", yR);
            _txtAlpn = new TextBox { Location = new Point(inpRX, yR), Width = inpRW, Text = "h2,http/1.1" };
            Controls.Add(_txtAlpn);
            yR += 28;

            AddLblR("Reality PublicKey (pbk):", yR);
            _txtPbk = new TextBox { Location = new Point(inpRX, yR), Width = inpRW, Font = new Font("Consolas", 8.5f) };
            Controls.Add(_txtPbk);
            yR += 28;

            AddLblR("Reality ShortId (sid):", yR);
            _txtSid = new TextBox { Location = new Point(inpRX, yR), Width = 135, Font = new Font("Consolas", 8.5f) };
            Controls.Add(_txtSid);
            yR += 28;

            AddLblR("Reality SpiderX (spx):", yR);
            _txtSpx = new TextBox { Location = new Point(inpRX, yR), Width = inpRW };
            Controls.Add(_txtSpx);
            yR += 28;

            AddLblR("Mldsa65Verify:", yR);
            _txtMldsa = new TextBox { Location = new Point(inpRX, yR), Width = inpRW, Font = new Font("Consolas", 8.5f) };
            Controls.Add(_txtMldsa);
            yR += 28;

            AddLblR("Cert SHA256 (pcs):", yR);
            _txtPcs = new TextBox { Location = new Point(inpRX, yR), Width = inpRW, Font = new Font("Consolas", 8.5f) };
            Controls.Add(_txtPcs);
            yR += 28;

            AddLblR("Verify Peer Name (vcn):", yR);
            _txtVcn = new TextBox { Location = new Point(inpRX, yR), Width = inpRW };
            Controls.Add(_txtVcn);
            yR += 28;

            AddLblR("Кодирование пакетов:", yR);
            _cmbPacketEnc = new ComboBox { Location = new Point(inpRX, yR), Width = 135, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbPacketEnc.Items.AddRange(new object[] { "", "xudp", "packet", "none" });
            _cmbPacketEnc.Enabled = (_proto == "vless");
            Controls.Add(_cmbPacketEnc);
            yR += 28;

            AddLblR("MTU:", yR);
            _numMtu = new NumericUpDown { Location = new Point(inpRX, yR), Width = 80, Minimum = 0, Maximum = 9000, Value = 1400 };
            _chkInsecure = new CheckBox { Text = "allowInsecure (SSL)", Location = new Point(inpRX + 90, yR + 2), AutoSize = true };
            Controls.Add(_numMtu);
            Controls.Add(_chkInsecure);

            // ================= ТРЕТЬЯ КОЛОНКА (X: 855..1160) =================
            int y3 = 12;
            int lbl3X = 855, lbl3W = 145, inp3X = 1005, inp3W = 155;

            void AddLbl3(string text, int top)
            {
                Controls.Add(new Label { Text = text, Location = new Point(lbl3X, top + 3), Width = lbl3W });
            }

            var hdrDpi = new Label
            {
                Text = "Обход DPI (Фрагментация TLS)",
                Location = new Point(lbl3X, y3),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 215),
                AutoSize = true
            };
            Controls.Add(hdrDpi);
            y3 += 26;

            _chkTlsFrag = new CheckBox { Text = "Вкл. фрагментацию TLS (tlshello)", Location = new Point(lbl3X, y3), AutoSize = true };
            _chkTlsFrag.CheckedChanged += (_, _) =>
            {
                _txtFragLen.Enabled = _chkTlsFrag.Checked;
                _txtFragInt.Enabled = _chkTlsFrag.Checked;
            };
            Controls.Add(_chkTlsFrag);
            y3 += 28;

            AddLbl3("Размер чанков (length):", y3);
            _txtFragLen = new TextBox { Location = new Point(inp3X, y3), Width = inp3W, Text = "10-30", Enabled = false };
            Controls.Add(_txtFragLen);
            y3 += 28;

            AddLbl3("Пауза (interval, мс):", y3);
            _txtFragInt = new TextBox { Location = new Point(inp3X, y3), Width = inp3W, Text = "10-20", Enabled = false };
            Controls.Add(_txtFragInt);
            y3 += 28;

            _chkRecFrag = new CheckBox { Text = "Вкл. фрагментацию записи TLS (record)", Location = new Point(lbl3X, y3), AutoSize = true };
            Controls.Add(_chkRecFrag);
            y3 += 36;

            var hdrMux = new Label
            {
                Text = "Мультиплексирование и TCP Brutal",
                Location = new Point(lbl3X, y3),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 215),
                AutoSize = true
            };
            Controls.Add(hdrMux);
            y3 += 26;

            AddLbl3("Мультиплексирование:", y3);
            _cmbMux = new ComboBox { Location = new Point(inp3X, y3), Width = inp3W, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbMux.Items.AddRange(new object[] { "По умолчанию", "h2mux", "smux", "yamux", "off" });
            _cmbMux.SelectedIndex = 0;
            _cmbMux.SelectedIndexChanged += (_, _) =>
            {
                string mVal = _cmbMux.SelectedItem?.ToString() ?? "По умолчанию";
                bool activeMux = mVal != "По умолчанию" && mVal != "off";
                _numMuxStreams.Enabled = activeMux;
                if (!activeMux && _chkBrutal.Checked)
                    _chkBrutal.Checked = false;
                _numBrutalSpeed.Enabled = _chkBrutal.Checked;
            };
            Controls.Add(_cmbMux);
            y3 += 28;

            AddLbl3("Потоков (min_streams):", y3);
            _numMuxStreams = new NumericUpDown { Location = new Point(inp3X, y3), Width = 80, Minimum = 1, Maximum = 64, Value = 8, Enabled = false };
            Controls.Add(_numMuxStreams);
            y3 += 32;

            _chkBrutal = new CheckBox { Text = "Включить TCP Brutal (для sing-box)", Location = new Point(lbl3X, y3), AutoSize = true, Enabled = true };
            _chkBrutal.CheckedChanged += (_, _) =>
            {
                if (_chkBrutal.Checked)
                {
                    string curMux = _cmbMux.SelectedItem?.ToString() ?? "По умолчанию";
                    if (curMux == "По умолчанию" || curMux == "off")
                        _cmbMux.SelectedItem = "h2mux";
                }
                _numBrutalSpeed.Enabled = _chkBrutal.Checked;
            };
            Controls.Add(_chkBrutal);
            y3 += 28;

            AddLbl3("Скорость Brutal (Мбит/с):", y3);
            _numBrutalSpeed = new NumericUpDown { Location = new Point(inp3X, y3), Width = 95, Minimum = 1, Maximum = 10000, Value = 100, Enabled = false };
            Controls.Add(_numBrutalSpeed);
            y3 += 32;

            _chkEch = new CheckBox { Text = "Включить ECH (Encrypted Client Hello)", Location = new Point(lbl3X, y3), AutoSize = true };
            _chkEch.CheckedChanged += (_, _) => _txtEchConfig.Enabled = _chkEch.Checked;
            Controls.Add(_chkEch);
            y3 += 26;

            AddLbl3("Конфигурация ECH:", y3);
            _txtEchConfig = new TextBox { Location = new Point(inp3X, y3), Width = inp3W, Font = new Font("Consolas", 8f), Enabled = false };
            Controls.Add(_txtEchConfig);

            // ================= НИЖНЯЯ ПАНЕЛЬ КНОПОК =================
            int btnY = 462;
            var btnOk = new Button
            {
                Text = "✔ Подтвердить",
                Location = new Point(14, btnY),
                Size = new Size(370, 32),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            var btnCopy = new Button { Text = "➕ Сохранить как копию", Location = new Point(398, btnY), Size = new Size(370, 32) };
            var btnCancel = new Button { Text = "Отмена", Location = new Point(782, btnY), Size = new Size(378, 32) };

            btnOk.Click += (_, _) => SaveAndClose(asCopy: false);
            btnCopy.Click += (_, _) => SaveAndClose(asCopy: true);
            btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[] { btnOk, btnCopy, btnCancel });
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void UpdateSecurityFieldsState()
        {
            string sec = _cmbSec.SelectedItem?.ToString() ?? "none";
            bool isTlsOrReal = sec is "tls" or "reality";
            bool isReal = sec == "reality";

            _txtSni.Enabled = isTlsOrReal;
            _cmbFp.Enabled = isTlsOrReal;
            _txtAlpn.Enabled = isTlsOrReal;
            _txtPbk.Enabled = isReal;
            _txtSid.Enabled = isReal;
            _txtSpx.Enabled = isReal;
            _txtMldsa.Enabled = isReal;
            _txtPcs.Enabled = (sec == "tls");
            _txtVcn.Enabled = (sec == "tls");
            _chkInsecure.Enabled = isTlsOrReal;
        }

        private void LoadFromServer()
        {
            var noNorm = new TransportNormalizationOptions
            {
                ReplaceRawWithTcp = false,
                ReplaceNoneWithTcp = false,
                ReplaceSplitHttpWithXhttp = false,
                ReplaceH2WithHttp = false,
                HiddifyCompatTls = false
            };

            var p = ProxyUriParser.ParseFull(_server.Uri, noNorm);
            if (p == null) return;

            if (!string.IsNullOrEmpty(p.CoreType) && _cmbCore.Items.Contains(p.CoreType))
                _cmbCore.SelectedItem = p.CoreType;
            else
                _cmbCore.SelectedIndex = 0;

            _txtName.Text = _server.Name;
            _txtAddr.Text = p.Addr;
            _numPort.Value = Math.Clamp(p.Port, 1, 65535);
            _txtCred.Text = (_proto is "vless" or "vmess") ? p.Uuid : p.Password;
            _cmbFlow.Text = p.Flow;
            _txtEnc.Text = (_proto == "ss") ? p.Method : p.Encryption;

            string netVal = string.IsNullOrEmpty(p.Net) ? "tcp" : p.Net;
            if (!_cmbNet.Items.Contains(netVal)) _cmbNet.Items.Add(netVal);
            _cmbNet.SelectedItem = netVal;

            _cmbMode.Text = p.Mode;
            _txtHost.Text = p.Host;
            _txtPath.Text = (netVal == "grpc") ? p.ServiceName : p.Path;
            _txtExtra.Text = p.Extra;

            string secVal = string.IsNullOrEmpty(p.Security) ? "none" : p.Security;
            if (!_cmbSec.Items.Contains(secVal)) _cmbSec.Items.Add(secVal);
            _cmbSec.SelectedItem = secVal;

            _txtSni.Text = p.Sni;
            _cmbFp.Text = p.Fp;
            _txtAlpn.Text = p.Alpn;
            _txtPbk.Text = p.Pbk;
            _txtSid.Text = p.Sid;
            _txtSpx.Text = p.Spx;
            _txtMldsa.Text = p.Mldsa65Verify;
            _txtPcs.Text = p.PinnedCertSha256;
            _txtVcn.Text = p.VerifyPeerCertByName;
            _cmbPacketEnc.Text = string.IsNullOrEmpty(p.PacketEncoding) ? "xudp" : p.PacketEncoding;
            _numMtu.Value = Math.Clamp(p.Mtu, 0, 9000);
            _chkInsecure.Checked = p.Insecure;

            _chkTlsFrag.Checked = p.TlsFragment;
            _txtFragLen.Text = string.IsNullOrEmpty(p.FragmentLength) ? "10-30" : p.FragmentLength;
            _txtFragInt.Text = string.IsNullOrEmpty(p.FragmentInterval) ? "10-20" : p.FragmentInterval;
            _chkRecFrag.Checked = p.TlsRecordFragment;

            if (!string.IsNullOrEmpty(p.MuxProtocol) && _cmbMux.Items.Contains(p.MuxProtocol))
                _cmbMux.SelectedItem = p.MuxProtocol;
            else
                _cmbMux.SelectedIndex = 0;

            _numMuxStreams.Value = Math.Clamp(p.MuxMaxStreams, 1, 64);
            _chkBrutal.Checked = p.BrutalEnable;
            _numBrutalSpeed.Value = Math.Clamp(p.BrutalSpeedMbps, 1, 10000);
            _chkEch.Checked = p.EchEnable;
            _txtEchConfig.Text = p.EchConfig;

            UpdateSecurityFieldsState();
        }

        private static string EscapePath(string path)
        {
            return Uri.EscapeDataString(path).Replace("%2F", "/").Replace("%2f", "/");
        }

        private void SaveAndClose(bool asCopy)
        {
            string addr = _txtAddr.Text.Trim();
            int port = (int)_numPort.Value;
            string cred = _txtCred.Text.Trim();
            string name = _txtName.Text.Trim();

            if (string.IsNullOrEmpty(addr) || string.IsNullOrEmpty(cred))
            {
                MessageBox.Show(this, "Адрес и UUID / Пароль не могут быть пустыми!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string net = _cmbNet.SelectedItem?.ToString() ?? "tcp";
            string sec = _cmbSec.SelectedItem?.ToString() ?? "none";

            if (_proto == "vmess")
            {
                var vmObj = new
                {
                    v = "2",
                    ps = name,
                    add = addr,
                    port = port.ToString(),
                    id = cred,
                    aid = "0",
                    scy = string.IsNullOrWhiteSpace(_txtEnc.Text) ? "auto" : _txtEnc.Text.Trim(),
                    net = (net == "raw" ? "tcp" : net),
                    type = string.IsNullOrWhiteSpace(_cmbMode.Text) ? "none" : _cmbMode.Text.Trim(),
                    host = _txtHost.Text.Trim(),
                    path = _txtPath.Text.Trim(),
                    tls = (sec == "tls" ? "tls" : ""),
                    sni = _txtSni.Text.Trim(),
                    fp = _cmbFp.Text.Trim(),
                    alpn = _txtAlpn.Text.Trim(),
                    allowInsecure = _chkInsecure.Checked ? 1 : 0
                };
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(vmObj)));
                ResultUri = $"vmess://{b64}";
            }
            else if (_proto == "ss")
            {
                string method = string.IsNullOrWhiteSpace(_txtEnc.Text) ? "aes-256-gcm" : _txtEnc.Text.Trim();
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{method}:{cred}"));
                string coreSel = _cmbCore.SelectedItem?.ToString() ?? "Авто";
                string coreQuery = coreSel != "Авто" ? $"?core={coreSel}" : "";
                ResultUri = $"ss://{b64}@{addr}:{port}{coreQuery}#{Uri.EscapeDataString(name)}";
            }
            else
            {
                var qp = new List<string>();
                if (_proto == "vless")
                {
                    string enc = string.IsNullOrWhiteSpace(_txtEnc.Text) ? "none" : _txtEnc.Text.Trim();
                    qp.Add($"encryption={Uri.EscapeDataString(enc)}");
                    if (!string.IsNullOrWhiteSpace(_cmbFlow.Text))
                        qp.Add($"flow={Uri.EscapeDataString(_cmbFlow.Text.Trim())}");
                }

                qp.Add($"security={sec}");
                if (sec is "tls" or "reality")
                {
                    if (!string.IsNullOrWhiteSpace(_txtSni.Text)) qp.Add($"sni={Uri.EscapeDataString(_txtSni.Text.Trim())}");
                    if (!string.IsNullOrWhiteSpace(_cmbFp.Text)) qp.Add($"fp={Uri.EscapeDataString(_cmbFp.Text.Trim())}");
                    if (!string.IsNullOrWhiteSpace(_txtAlpn.Text)) qp.Add($"alpn={Uri.EscapeDataString(_txtAlpn.Text.Trim())}");

                    if (sec == "reality")
                    {
                        if (!string.IsNullOrWhiteSpace(_txtPbk.Text)) qp.Add($"pbk={Uri.EscapeDataString(_txtPbk.Text.Trim())}");
                        if (!string.IsNullOrWhiteSpace(_txtSid.Text)) qp.Add($"sid={Uri.EscapeDataString(_txtSid.Text.Trim())}");
                        if (!string.IsNullOrWhiteSpace(_txtSpx.Text) && _txtSpx.Text.Trim() != "/") qp.Add($"spx={EscapePath(_txtSpx.Text.Trim())}");
                        if (!string.IsNullOrWhiteSpace(_txtMldsa.Text)) qp.Add($"mldsa65Verify={Uri.EscapeDataString(_txtMldsa.Text.Trim())}");
                    }
                    else
                    {
                        if (_chkInsecure.Checked) qp.Add("allowInsecure=1");
                        if (!string.IsNullOrWhiteSpace(_txtPcs.Text)) qp.Add($"pcs={Uri.EscapeDataString(_txtPcs.Text.Trim())}");
                        if (!string.IsNullOrWhiteSpace(_txtVcn.Text)) qp.Add($"vcn={Uri.EscapeDataString(_txtVcn.Text.Trim())}");
                    }
                }

                qp.Add($"type={net}");
                if (!string.IsNullOrWhiteSpace(_cmbMode.Text) && _cmbMode.Text.Trim() != "none")
                    qp.Add($"mode={Uri.EscapeDataString(_cmbMode.Text.Trim())}");
                if (!string.IsNullOrWhiteSpace(_txtHost.Text))
                    qp.Add($"host={Uri.EscapeDataString(_txtHost.Text.Trim())}");

                if (!string.IsNullOrWhiteSpace(_txtPath.Text))
                {
                    string pVal = _txtPath.Text.Trim();
                    if (net == "grpc")
                        qp.Add($"serviceName={Uri.EscapeDataString(pVal)}");
                    else
                        qp.Add($"path={EscapePath(pVal)}");
                }

                if (!string.IsNullOrWhiteSpace(_txtExtra.Text))
                    qp.Add($"extra={Uri.EscapeDataString(_txtExtra.Text.Trim())}");

                if (_proto == "vless")
                {
                    if (!string.IsNullOrWhiteSpace(_cmbPacketEnc.Text))
                        qp.Add($"packetEncoding={Uri.EscapeDataString(_cmbPacketEnc.Text.Trim())}");
                    if (_numMtu.Value > 0)
                        qp.Add($"mtu={(int)_numMtu.Value}");
                }

                if (_chkTlsFrag.Checked)
                {
                    string fLen = string.IsNullOrWhiteSpace(_txtFragLen.Text) ? "10-30" : _txtFragLen.Text.Trim();
                    string fInt = string.IsNullOrWhiteSpace(_txtFragInt.Text) ? "10-20" : _txtFragInt.Text.Trim();
                    qp.Add($"fragment={Uri.EscapeDataString($"{fLen},{fInt}")}");
                }
                if (_chkRecFrag.Checked)
                    qp.Add("recordFrag=1");

                if (_chkEch.Checked)
                {
                    qp.Add("ech=1");
                    if (!string.IsNullOrWhiteSpace(_txtEchConfig.Text))
                        qp.Add($"echConfig={Uri.EscapeDataString(_txtEchConfig.Text.Trim())}");
                }

                string muxSel = _cmbMux.SelectedItem?.ToString() ?? "По умолчанию";
                if (muxSel != "По умолчанию")
                {
                    qp.Add($"mux={muxSel}");
                    if (muxSel != "off")
                    {
                        qp.Add($"muxStreams={(int)_numMuxStreams.Value}");
                        if (_chkBrutal.Checked && _numBrutalSpeed.Value > 0)
                            qp.Add($"brutal={(int)_numBrutalSpeed.Value}");
                    }
                }

                string coreSel = _cmbCore.SelectedItem?.ToString() ?? "Авто";
                if (coreSel != "Авто")
                    qp.Add($"core={coreSel}");

                string schemeOut = _proto == "hy2" ? "hysteria2" : _proto;
                ResultUri = $"{schemeOut}://{Uri.EscapeDataString(cred)}@{addr}:{port}?{string.Join("&", qp)}#{Uri.EscapeDataString(name)}";
            }

            IsCopyMode = asCopy;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}


