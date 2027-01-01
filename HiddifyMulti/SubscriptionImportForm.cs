using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class SubscriptionImportForm : Form
    {
        private readonly string _currentProfile;
        private readonly List<string> _profileList;
        private readonly int? _activeProxyPort;

        private TextBox _edtUrl = null!;
        private ComboBox _cmbProfile = null!;
        private CheckBox _chkUseProxy = null!;
        private CheckBox _chkSaveUrl = null!;
        private CheckBox _chkReplaceOld = null!;

        public string SubscriptionUrl { get; private set; } = "";
        public string TargetProfile { get; private set; } = "";
        public bool UseActiveProxy { get; private set; }
        public bool SaveUrlForProfile { get; private set; }
        public bool ReplaceExistingServers { get; private set; }

        public SubscriptionImportForm(
            string currentProfile,
            List<string> profileList,
            string? savedUrl,
            int? activeProxyPort)
        {
            _currentProfile = currentProfile;
            _profileList = profileList;
            _activeProxyPort = activeProxyPort;

            Text = "🌐 Импорт подписки по ссылке (HTTP / HTTPS)";
            Size = new Size(520, 290);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents(savedUrl ?? "");
        }

        private void InitializeComponents(string savedUrl)
        {
            var lblUrl = new Label
            {
                Text = "URL подписки (поддерживаются Base64 и обычный список ссылок):",
                Location = new Point(12, 12),
                Size = new Size(480, 20)
            };

            _edtUrl = new TextBox
            {
                Text = savedUrl,
                Location = new Point(12, 36),
                Size = new Size(445, 24),
                Font = new Font("Consolas", 9f)
            };

            var btnPaste = new Button
            {
                Text = "📋",
                Location = new Point(462, 35),
                Size = new Size(30, 26)
            };
            btnPaste.Click += (_, _) =>
            {
                string clip = Clipboard.GetText().Trim();
                if (!string.IsNullOrEmpty(clip))
                    _edtUrl.Text = clip;
            };

            var lblProf = new Label
            {
                Text = "Добавить в профиль:",
                Location = new Point(12, 74),
                Width = 140
            };

            _cmbProfile = new ComboBox
            {
                Location = new Point(158, 70),
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbProfile.Items.AddRange(_profileList.ToArray());
            _cmbProfile.SelectedItem = _currentProfile;
            if (_cmbProfile.SelectedIndex < 0 && _cmbProfile.Items.Count > 0)
                _cmbProfile.SelectedIndex = 0;

            _chkUseProxy = new CheckBox
            {
                Text = _activeProxyPort.HasValue
                    ? $"Загружать через активный локальный прокси (порт {_activeProxyPort.Value})"
                    : "Загружать через локальный прокси (нет активных слотов)",
                Location = new Point(12, 106),
                AutoSize = true,
                Enabled = _activeProxyPort.HasValue,
                Checked = _activeProxyPort.HasValue
            };

            _chkSaveUrl = new CheckBox
            {
                Text = "Запомнить этот URL подписки для выбранного профиля (для автообновления)",
                Location = new Point(12, 134),
                AutoSize = true,
                Checked = true
            };

            _chkReplaceOld = new CheckBox
            {
                Text = "Очистить текущие неактивные серверы профиля перед загрузкой новых",
                Location = new Point(12, 162),
                AutoSize = true,
                Checked = false
            };

            var btnLoad = new Button
            {
                Text = "⬇ Загрузить подписку",
                Location = new Point(12, 202),
                Size = new Size(210, 32)
            };

            var btnCancel = new Button
            {
                Text = "Отмена",
                Location = new Point(362, 202),
                Size = new Size(130, 32)
            };

            btnLoad.Click += (_, _) =>
            {
                string url = _edtUrl.Text.Trim();
                if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
                    (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
                {
                    MessageBox.Show(this,
                        "Укажите корректный HTTP или HTTPS адрес подписки!",
                        "Некорректный URL",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                SubscriptionUrl = url;
                TargetProfile = _cmbProfile.SelectedItem?.ToString() ?? _currentProfile;
                UseActiveProxy = _chkUseProxy.Checked && _activeProxyPort.HasValue;
                SaveUrlForProfile = _chkSaveUrl.Checked;
                ReplaceExistingServers = _chkReplaceOld.Checked;

                DialogResult = DialogResult.OK;
                Close();
            };

            btnCancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            AcceptButton = btnLoad;
            CancelButton = btnCancel;

            Controls.AddRange(new Control[]
            {
                lblUrl, _edtUrl, btnPaste,
                lblProf, _cmbProfile,
                _chkUseProxy, _chkSaveUrl, _chkReplaceOld,
                btnLoad, btnCancel
            });
        }
    }
}
