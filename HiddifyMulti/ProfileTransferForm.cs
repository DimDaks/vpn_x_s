using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HiddifyMulti
{
    // ==========================================================================
    // ОКНО ПЕРЕНОСА ИЛИ КОПИРОВАНИЯ СЕРВЕРОВ МЕЖДУ ПРОФИЛЯМИ
    // ==========================================================================
    public class ProfileTransferForm : Form
    {
        private readonly string _currentProfile;
        private readonly List<string> _otherProfiles;
        private readonly int _selectedCount;

        private ComboBox _cmbTarget = null!;
        private RadioButton _radMove = null!;
        private CheckBox _chkSkip = null!;

        public string TargetProfile { get; private set; } = "";
        public bool IsMove { get; private set; }
        public bool SkipDuplicates { get; private set; }

        public ProfileTransferForm(string currentProfile, IEnumerable<string> allProfiles, int selectedCount)
        {
            _currentProfile = currentProfile;
            _otherProfiles = allProfiles.Where(p => p != currentProfile).ToList();
            _selectedCount = selectedCount;

            Text = "📦 Перенос серверов в другой профиль";
            Size = new Size(395, 225);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents();
        }

        private void InitializeComponents()
        {
            var lbl = new Label
            {
                Text = $"Выбрано серверов: {_selectedCount} шт. (из профиля «{_currentProfile}»)",
                Location = new Point(12, 12),
                Size = new Size(360, 22)
            };

            var lblT = new Label { Text = "Целевой профиль:", Location = new Point(12, 44), Width = 125 };
            _cmbTarget = new ComboBox
            {
                Location = new Point(142, 41),
                Width = 225,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbTarget.Items.AddRange(_otherProfiles.ToArray());
            if (_cmbTarget.Items.Count > 0) _cmbTarget.SelectedIndex = 0;

            _radMove = new RadioButton
            {
                Text = $"Переместить (удалить из «{_currentProfile}»)",
                Location = new Point(12, 74),
                AutoSize = true,
                Checked = true
            };

            var radCopy = new RadioButton
            {
                Text = $"Скопировать (оставить копию в «{_currentProfile}»)",
                Location = new Point(12, 98),
                AutoSize = true
            };

            _chkSkip = new CheckBox
            {
                Text = "Пропускать дубликаты, если сервер уже есть в профиле",
                Location = new Point(12, 124),
                AutoSize = true,
                Checked = true
            };

            var btnOk = new Button { Text = "✔ Выполнить", Location = new Point(12, 154), Size = new Size(172, 28) };
            var btnCancel = new Button { Text = "Отмена", Location = new Point(195, 154), Size = new Size(172, 28) };

            btnOk.Click += (_, _) =>
            {
                string target = _cmbTarget.SelectedItem?.ToString() ?? "";
                if (string.IsNullOrEmpty(target) || target == _currentProfile) return;

                TargetProfile = target;
                IsMove = _radMove.Checked;
                SkipDuplicates = _chkSkip.Checked;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnCancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Controls.AddRange(new Control[] { lbl, lblT, _cmbTarget, _radMove, radCopy, _chkSkip, btnOk, btnCancel });
        }
    }

    // ==========================================================================
    // ОКНО ПОЛЬЗОВАТЕЛЬСКОЙ ЗАМЕТКИ / КОММЕНТАРИЯ К СЕРВЕРУ (comments.ini)
    // ==========================================================================
    public class ServerCommentForm : Form
    {
        private readonly ServerNode _server;
        private TextBox _edtComment = null!;

        public string CommentText { get; private set; } = "";
        public bool IsDeleted { get; private set; }

        public ServerCommentForm(ServerNode server, string? currentComment)
        {
            _server = server;
            string initVal = (currentComment ?? "").Replace("\n", "\r\n");

            Text = $"📝 Заметка к серверу — №{_server.Id}";
            Size = new Size(445, 225);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents(initVal);
        }

        private void InitializeComponents(string initVal)
        {
            var lbl = new Label
            {
                Text = $"Комментарий для «{_server.Name}» ({_server.Type} | {_server.Net}):",
                Location = new Point(12, 12),
                Size = new Size(405, 22)
            };

            _edtComment = new TextBox
            {
                Text = initVal,
                Location = new Point(12, 38),
                Size = new Size(405, 105),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical
            };

            var btnSave = new Button { Text = "💾 Сохранить", Location = new Point(12, 152), Size = new Size(135, 28) };
            var btnDel = new Button { Text = "🗑 Удалить заметку", Location = new Point(155, 152), Size = new Size(135, 28) };
            var btnCanc = new Button { Text = "Отмена", Location = new Point(298, 152), Size = new Size(119, 28) };

            btnSave.Click += (_, _) =>
            {
                string txt = _edtComment.Text.Replace("\r", "").Trim();
                CommentText = txt;
                IsDeleted = string.IsNullOrEmpty(txt);
                DialogResult = DialogResult.OK;
                Close();
            };

            btnDel.Click += (_, _) =>
            {
                CommentText = "";
                IsDeleted = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnCanc.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Controls.AddRange(new Control[] { lbl, _edtComment, btnSave, btnDel, btnCanc });
        }
    }
}
