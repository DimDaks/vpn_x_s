using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class BgMonitorSettings
    {
        public bool Enabled { get; set; }
        public string TargetProfile { get; set; } = "<Неактивные>";
        public int BatchSize { get; set; } = 5;
        public int IntervalSec { get; set; } = 60;
        public int TimeoutMs { get; set; } = 6000;
        public int Filter { get; set; } = 1;
        public bool NoDigits { get; set; } = true;
    }

    public class BgMonitorForm : Form
    {
        private readonly List<string> _profileList;
        private CheckBox _chkEn = null!;
        private ComboBox _cmbProf = null!;
        private NumericUpDown _numBatch = null!;
        private NumericUpDown _numInt = null!;
        private NumericUpDown _numTout = null!;
        private ComboBox _cmbFilt = null!;
        private CheckBox _chkNoDig = null!;

        public BgMonitorSettings Settings { get; }
        public bool RunImmediately { get; private set; }

        public BgMonitorForm(BgMonitorSettings currentSettings, List<string> profileList)
        {
            Settings = new BgMonitorSettings
            {
                Enabled = currentSettings.Enabled,
                TargetProfile = currentSettings.TargetProfile,
                BatchSize = currentSettings.BatchSize,
                IntervalSec = currentSettings.IntervalSec,
                TimeoutMs = currentSettings.TimeoutMs,
                Filter = currentSettings.Filter,
                NoDigits = currentSettings.NoDigits
            };
            _profileList = profileList;

            Text = "🩺 Фоновый мониторинг серверов (живой пульс)";
            Size = new Size(415, 315);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents();
        }

        private void InitializeComponents()
        {
            _chkEn = new CheckBox
            {
                Text = "Включить фоновую проверку случайных серверов",
                Location = new Point(12, 12),
                AutoSize = true,
                Checked = Settings.Enabled
            };

            var lblProf = new Label { Text = "Профиль для проверки:", Location = new Point(12, 46), Width = 185 };
            _cmbProf = new ComboBox { Location = new Point(205, 42), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbProf.Items.Add("<Неактивные>");
            _cmbProf.Items.Add("<Все профили>");
            foreach (var p in _profileList) _cmbProf.Items.Add(p);
            _cmbProf.SelectedItem = Settings.TargetProfile;
            if (_cmbProf.SelectedIndex < 0) _cmbProf.SelectedIndex = 0;

            var lblBatch = new Label { Text = "Проверять за один раз (шт.):", Location = new Point(12, 78), Width = 185 };
            _numBatch = new NumericUpDown
            {
                Location = new Point(205, 75),
                Width = 70,
                Minimum = 1,
                Maximum = 20,
                Value = Math.Clamp(Settings.BatchSize, 1, 20)
            };

            var lblInt = new Label { Text = "Пауза между циклами (сек.):", Location = new Point(12, 110), Width = 185 };
            _numInt = new NumericUpDown
            {
                Location = new Point(205, 107),
                Width = 70,
                Minimum = 5,
                Maximum = 3600,
                Value = Math.Clamp(Settings.IntervalSec, 5, 3600)
            };

            var lblTout = new Label { Text = "Таймаут одного запроса (мс):", Location = new Point(12, 142), Width = 185 };
            _numTout = new NumericUpDown
            {
                Location = new Point(205, 139),
                Width = 80,
                Minimum = 2000,
                Maximum = 30000,
                Increment = 500,
                Value = Math.Clamp(Settings.TimeoutMs, 2000, 30000)
            };

            var lblFilt = new Label { Text = "Какие серверы выбирать:", Location = new Point(12, 174), Width = 185 };
            _cmbFilt = new ComboBox { Location = new Point(205, 171), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbFilt.Items.AddRange(new object[]
            {
                "Пустые (—) и Таймаут",
                "Только с Таймаутом",
                "Только пустые (—)",
                "Все серверы (случайно)"
            });
            _cmbFilt.SelectedIndex = Math.Clamp(Settings.Filter - 1, 0, 3);

            _chkNoDig = new CheckBox
            {
                Text = "Без цифр задержки (ставить «🟢 Живой» вместо мс)",
                Location = new Point(12, 206),
                AutoSize = true,
                Checked = Settings.NoDigits
            };

            var btnSave = new Button { Text = "💾 Сохранить", Location = new Point(12, 238), Size = new Size(135, 28) };
            var btnRunNow = new Button { Text = "▶ Запустить сейчас", Location = new Point(155, 238), Size = new Size(135, 28) };
            var btnClose = new Button { Text = "Закрыть", Location = new Point(298, 238), Size = new Size(87, 28) };

            btnSave.Click += (_, _) =>
            {
                CollectSettings();
                RunImmediately = false;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnRunNow.Click += (_, _) =>
            {
                _chkEn.Checked = true;
                CollectSettings();
                RunImmediately = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnClose.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Controls.AddRange(new Control[]
            {
                _chkEn, lblProf, _cmbProf, lblBatch, _numBatch, lblInt, _numInt,
                lblTout, _numTout, lblFilt, _cmbFilt, _chkNoDig, btnSave, btnRunNow, btnClose
            });
        }

        private void CollectSettings()
        {
            Settings.Enabled = _chkEn.Checked;
            Settings.TargetProfile = _cmbProf.SelectedItem?.ToString() ?? "<Неактивные>";
            Settings.BatchSize = (int)_numBatch.Value;
            Settings.IntervalSec = (int)_numInt.Value;
            Settings.TimeoutMs = (int)_numTout.Value;
            Settings.Filter = _cmbFilt.SelectedIndex + 1;
            Settings.NoDigits = _chkNoDig.Checked;
        }
    }
}
