using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace HiddifyMulti
{
    // ==========================================================================
    // ОКНО ПРИВЯЗКИ ДОМЕНОВ К КОНКРЕТНОМУ СЕРВЕРУ
    // ==========================================================================
    public class DomainRouteForm : Form
    {
        private readonly ServerNode _server;
        private TextBox _edtDomains = null!;

        public List<string> CleanedDomains { get; private set; } = new();
        public bool IsCleared { get; private set; }

        public DomainRouteForm(ServerNode server, string? currentDomainsCsv)
        {
            _server = server;
            string initVal = (currentDomainsCsv ?? "").Replace(",", "\r\n");

            Text = $"🎯 Привязка сайтов к серверу — №{_server.Id}";
            Size = new Size(465, 290);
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
                Text = $"Укажите домены (по одному на строке или через запятую), которые пойдут строго через «{_server.Name}»:",
                Location = new Point(12, 12),
                Size = new Size(425, 34)
            };

            _edtDomains = new TextBox
            {
                Text = initVal,
                Location = new Point(12, 50),
                Size = new Size(425, 130),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f)
            };

            var lblHint = new Label
            {
                Text = "Пример: youtube.com, googlevideo.com, ytimg.com (поддомены учитываются автоматически).",
                Location = new Point(12, 186),
                Size = new Size(425, 20),
                ForeColor = Color.Gray
            };

            var btnSave = new Button { Text = "💾 Сохранить", Location = new Point(12, 212), Size = new Size(140, 28) };
            var btnClear = new Button { Text = "🧹 Очистить все", Location = new Point(160, 212), Size = new Size(135, 28) };
            var btnCancel = new Button { Text = "Отмена", Location = new Point(303, 212), Size = new Size(134, 28) };

            btnSave.Click += (_, _) =>
            {
                CleanedDomains = _edtDomains.Text
                    .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => Regex.Replace(x.Trim().ToLowerInvariant(), @"^https?://|/.*$", ""))
                    .Where(x => x.Length > 0)
                    .Distinct()
                    .ToList();

                IsCleared = CleanedDomains.Count == 0;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnClear.Click += (_, _) =>
            {
                CleanedDomains.Clear();
                IsCleared = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnCancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Controls.AddRange(new Control[] { lbl, _edtDomains, lblHint, btnSave, btnClear, btnCancel });
        }
    }

    // ==========================================================================
    // ОКНО ПРОСМОТРА И УПРАВЛЕНИЯ ВСЕМИ ПРИВЯЗАННЫМИ ДОМЕНАМИ (routes.ini)
    // ==========================================================================
    public class AllDomainRoutesForm : Form
    {
        private readonly Dictionary<string, string> _domainRoutes;
        private readonly Dictionary<string, ServerNode> _serversByCanonKey;
        private readonly string _routesIniPath;
        private readonly Action<string> _onRouteDeleted;

        private ListView _rLv = null!;
        private readonly Dictionary<int, (ServerNode? srv, string key)> _rowMap = new();

        public ServerNode? ServerToEdit { get; private set; }
        public bool RoutesChanged { get; private set; }

        public AllDomainRoutesForm(
            Dictionary<string, string> domainRoutes,
            IEnumerable<ServerNode> allServers,
            string routesIniPath,
            Action<string> onRouteDeleted)
        {
            _domainRoutes = domainRoutes;
            _serversByCanonKey = allServers
                .GroupBy(s => s.CanonKey)
                .ToDictionary(g => g.Key, g => g.First());
            _routesIniPath = routesIniPath;
            _onRouteDeleted = onRouteDeleted;

            Text = "🎯 Все привязанные домены (routes.ini)";
            Size = new Size(650, 340);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents();
            FillRoutesListView();
        }

        private void InitializeComponents()
        {
            var lbl = new Label
            {
                Text = "Двойной клик по строке — изменить список доменов этого сервера:",
                Location = new Point(12, 12),
                AutoSize = true
            };

            _rLv = new ListView
            {
                Location = new Point(12, 36),
                Size = new Size(610, 215),
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            _rLv.Columns.Add("Профиль", 95);
            _rLv.Columns.Add("№", 45);
            _rLv.Columns.Add("Сервер", 190);
            _rLv.Columns.Add("Привязанные домены", 270);

            var btnEdit = new Button { Text = "✏ Изменить выбранное", Location = new Point(12, 260), Size = new Size(160, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            var btnDel = new Button { Text = "🗑 Удалить привязку", Location = new Point(180, 260), Size = new Size(155, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            var btnFile = new Button { Text = "📂 Открыть routes.ini", Location = new Point(343, 260), Size = new Size(145, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            var btnClose = new Button { Text = "Закрыть", Location = new Point(496, 260), Size = new Size(126, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };

            _rLv.DoubleClick += (_, _) => EditSelected();
            btnEdit.Click += (_, _) => EditSelected();

            btnDel.Click += (_, _) =>
            {
                if (_rLv.SelectedIndices.Count == 0) return;
                int rIdx = _rLv.SelectedIndices[0];
                if (!_rowMap.TryGetValue(rIdx, out var item)) return;

                _onRouteDeleted(item.key);
                RoutesChanged = true;
                FillRoutesListView();
            };

            btnFile.Click += (_, _) =>
            {
                IniHelper.EnsureUtf16Le(_routesIniPath);
                Process.Start("notepad.exe", _routesIniPath);
            };

            btnClose.Click += (_, _) => Close();

            Controls.AddRange(new Control[] { lbl, _rLv, btnEdit, btnDel, btnFile, btnClose });
        }

        private void FillRoutesListView()
        {
            _rLv.Items.Clear();
            _rowMap.Clear();

            int idx = 0;
            foreach (var kv in _domainRoutes)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (_serversByCanonKey.TryGetValue(kv.Key, out var s))
                {
                    _rLv.Items.Add(new ListViewItem(new[] { s.Profile, s.Id.ToString(), s.Name, kv.Value }));
                    _rowMap[idx] = (s, kv.Key);
                }
                else
                {
                    string shortKey = kv.Key.Length > 35 ? kv.Key[..35] + "..." : kv.Key;
                    _rLv.Items.Add(new ListViewItem(new[] { "Не найден", "—", shortKey, kv.Value }));
                    _rowMap[idx] = (null, kv.Key);
                }
                idx++;
            }
        }

        private void EditSelected()
        {
            if (_rLv.SelectedIndices.Count == 0) return;
            int rIdx = _rLv.SelectedIndices[0];
            if (!_rowMap.TryGetValue(rIdx, out var item)) return;

            if (item.srv != null)
            {
                ServerToEdit = item.srv;
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                MessageBox.Show(this,
                    "Сервер для этой привязки удалён из баз профилей. Вы можете удалить саму привязку.",
                    "Сервер не найден",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }
}
