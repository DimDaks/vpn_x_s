// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 5 (Часть 1 из 3)
// ==============================================================================
// Файл: MainForm.UiAndDialogs.cs (склеить 3 части по порядку в один файл)
// Содержит: построение GUI (InitializeUi) на VirtualMode + BufferedListView,
// нативную отрисовку чекбоксов, горячие клавиши, переключение TUN / Сист. / Обход РФ,
// сортировку и Drag & Drop строк.
// ==============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public partial class MainForm
    {
        private readonly string[] _colHeaders = { "№", "Тип", "Псевдоним", "Адрес", "Порт", "Транспорт", "Лок. порт", "Задержка", "Скорость" };
        private int _dragStartIdx = -1;
        private int _lastHoverIdx = -1;

        private void InitializeUi()
        {
            Text = $"HiddifyMulti [{_instanceName}] — Менеджер прокси";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 9f);
            Size = new Size(1060, 540);
            MinimumSize = new Size(420, 260);
            KeyPreview = true;

            _btnImport = new Button { Text = "📥 Импорт ▾", Location = new Point(12, 10), Size = new Size(88, 28) };
            _btnImport.Click += (_, _) => ShowImportMenu();

            _btnActions = new Button { Text = "⚙", Location = new Point(104, 10), Size = new Size(34, 28) };
            _btnActions.Click += (_, _) => ShowActionsMenu();

            _cmbProfile = new ComboBox
            {
                Location = new Point(144, 12),
                Size = new Size(135, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbProfile.Items.AddRange(_profileList.ToArray());
            _cmbProfile.SelectedItem = _currentProfile;
            _cmbProfile.SelectedIndexChanged += (_, _) =>
            {
                if (!_suppressProfileEvent && _cmbProfile.SelectedItem is string s && s != _currentProfile)
                    SwitchProfile(s);
            };

            _btnProfMenu = new Button { Text = "▾", Location = new Point(283, 10), Size = new Size(28, 28) };
            _btnProfMenu.Click += (_, _) => ShowProfileMenu();

            _chkTun = new CheckBox { Text = "TUN", Location = new Point(320, 14), AutoSize = true, Checked = _tunMode };
            _chkTun.Click += (_, _) => OnTunToggle();

            _chkSysProxy = new CheckBox { Text = "Сист.", Location = new Point(372, 14), AutoSize = true, Checked = _sysProxyMode };
            _chkSysProxy.Click += (_, _) => OnSysProxyToggle();

            var lblTest = new Label { Text = "Тест:", Location = new Point(430, 15), AutoSize = true };
            _edtTestSpec = new TextBox { Text = _testSpecStr, Location = new Point(466, 12), Size = new Size(48, 24) };
            _edtTestSpec.TextChanged += (_, _) =>
            {
                _testSpecStr = _edtTestSpec.Text.Trim();
                IniHelper.Write(_configIni, "Ping", "TestSpec", _testSpecStr);
                SetStatus($"Параметр теста обновлён: {(string.IsNullOrEmpty(_testSpecStr) ? "0" : _testSpecStr)}");
            };

            var lblSearch = new Label { Text = "Поиск:", Location = new Point(524, 15), AutoSize = true };
            _edtSearch = new TextBox { Location = new Point(568, 12), Size = new Size(135, 24) };
            _edtSearch.TextChanged += (_, _) => RefreshListView();

            _btnClearSearch = new Button { Text = "✕", Location = new Point(706, 12), Size = new Size(24, 24) };
            _btnClearSearch.Click += (_, _) => { _edtSearch.Text = ""; RefreshListView(); };

            _lblStats = new Label
            {
                Text = "О —",
                Location = new Point(734, 15),
                Size = new Size(298, 20),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.Gray,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            _lv = new BufferedListView
            {
                Location = new Point(12, 46),
                Size = new Size(1020, 425),
                View = View.Details,
                VirtualMode = true,
                OwnerDraw = true,
                FullRowSelect = true,
                GridLines = true,
                AllowColumnReorder = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            int[] defWidths = { 54, 68, 250, 185, 52, 95, 72, 85, 85 };
            for (int i = 0; i < _colHeaders.Length; i++)
                _lv.Columns.Add(_colHeaders[i], defWidths[i]);

            _lv.RetrieveVirtualItem += OnLvRetrieveVirtualItem;
            _lv.DrawColumnHeader += (_, e) => e.DrawDefault = true;
            _lv.DrawItem += (_, _) => { };
            _lv.DrawSubItem += OnLvDrawSubItem;
            _lv.ColumnClick += OnLvColumnClick;
            _lv.MouseDoubleClick += OnLvMouseDoubleClick;
            _lv.MouseUp += OnLvMouseUp;
            _lv.MouseDown += OnLvMouseDown;
            _lv.MouseMove += OnLvMouseMove;
            _lv.SelectedIndexChanged += (_, _) => OnServerSelectionChanged();

            _rowToolTip = new ToolTip { InitialDelay = 200, ReshowDelay = 100 };

            _lblStatus = new Label
            {
                Text = "Готово. Галочка слева включает прокси (3080) или TUN. Выделите несколько строк для авто-ротации. Esc — стоп.",
                Location = new Point(12, 476),
                Size = new Size(1020, 20),
                ForeColor = Color.Gray,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            Controls.AddRange(new Control[]
            {
                _btnImport, _btnActions, _cmbProfile, _btnProfMenu,
                _chkTun, _chkSysProxy, lblTest, _edtTestSpec,
                lblSearch, _edtSearch, _btnClearSearch, _lblStats,
                _lv, _lblStatus
            });

            KeyDown += OnMainFormKeyDown;
            FormClosing += OnMainFormClosing;
        }

        private void OnMainFormKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && (_isAutoRotating || _isTesting || _pendingBatchTest != null))
            {
                if (_isAutoRotating) StopAutoRotate();
                if (_isTesting || _pendingBatchTest != null) RequestStopTest();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.C && ActiveControl == _lv)
            {
                ExportSelectedToClipboard(false);
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.V && ActiveControl != _edtSearch && ActiveControl != _edtTestSpec)
            {
                ImportFromClipboard();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.A && ActiveControl == _lv)
            {
                _lv.BeginUpdate();
                for (int i = 0; i < _visibleServers.Count; i++)
                    _lv.SelectedIndices.Add(i);
                _lv.EndUpdate();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Delete && ActiveControl == _lv)
            {
                DeleteSelected();
                e.Handled = true;
            }
        }

        private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
        {
            _autoRotateCts?.Cancel();
            _testCts?.Cancel();
            _bgTimer.Stop();
            _failoverTimer.Stop();

            SystemUtils.SetWindowsSystemProxy(false);
            SaveWindowAndColumns();
            foreach (var profName in _profileList)
                SaveDatabase(profName);

            foreach (var info in _runningSlots.Values.ToList())
            {
                CoreProcessRunner.StopProcessSafe(info.CoreProcess);
                foreach (var bp in info.BridgeProcesses) CoreProcessRunner.StopProcessSafe(bp);
            }
            _runningSlots.Clear();
            CoreProcessRunner.KillOrphanedCores(_workBaseDir);
            try { if (Directory.Exists(_workBaseDir)) Directory.Delete(_workBaseDir, true); } catch { }
        }

        // ======================================================================
        // ПЕРЕКЛЮЧЕНИЕ TUN / СИСТЕМНЫЙ ПРОКСИ / ОБХОД РФ
        // ======================================================================
        private async void OnTunToggle()
        {
            bool wantTun = _chkTun.Checked;
            if (wantTun == _tunMode) return;

            if (wantTun && _sysProxyMode)
            {
                _sysProxyMode = false;
                _chkSysProxy.Checked = false;
                IniHelper.Write(_configIni, "Main", "SysProxyMode", "0");
                SystemUtils.SetWindowsSystemProxy(false);
            }

            if (wantTun && !SystemUtils.IsAdministrator())
            {
                IniHelper.Write(_configIni, "Main", "TunMode", "1");
                SaveDatabase(_currentProfile);
                try
                {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" });
                    Environment.Exit(0);
                }
                catch
                {
                    _chkTun.Checked = false;
                    _tunMode = false;
                    IniHelper.Write(_configIni, "Main", "TunMode", "0");
                    MessageBox.Show("Для работы режима TUN требуются права администратора.", "Отказ в доступе", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            _tunMode = wantTun;
            IniHelper.Write(_configIni, "Main", "TunMode", _tunMode ? "1" : "0");
            await RestartActiveSlotsAsync();
            SetStatus(_tunMode ? "Режим TUN (Kill Switch) включён." : "Режим TUN выключен (работа только через локальный порт).");
        }

        private void OnSysProxyToggle()
        {
            _sysProxyMode = _chkSysProxy.Checked;
            IniHelper.Write(_configIni, "Main", "SysProxyMode", _sysProxyMode ? "1" : "0");

            if (_sysProxyMode && _tunMode)
            {
                _chkTun.Checked = false;
                OnTunToggle();
                return;
            }
            UpdateSystemProxyState();
            SetStatus(_sysProxyMode ? "Системный прокси Windows включён." : "Системный прокси Windows выключен.");
        }

        private async Task ToggleBypassRuAsync()
        {
            _bypassRu = !_bypassRu;
            IniHelper.Write(_configIni, "Main", "BypassRu", _bypassRu ? "1" : "0");
            await RestartActiveSlotsAsync();
            SetStatus(_bypassRu ? "Обход РФ включён (российские сайты и IP идут напрямую)." : "Обход РФ выключен (весь трафик 100% через VPN).");
        }

        private async Task RestartActiveSlotsAsync()
        {
            if (_runningSlots.Count == 0) { UpdateSystemProxyState(); UpdateStats(); return; }

            var activeList = _runningSlots.Values.Select(x => x.Server).ToList();
            foreach (var srv in activeList)
            {
                StopServerProxy(srv, skipSave: true);
                InvalidateServerRow(srv.Uid);
            }

            var toStart = _tunMode ? activeList.Take(1) : activeList;
            foreach (var srv in toStart)
            {
                if (await StartServerProxyAsync(srv, silent: true))
                    InvalidateServerRow(srv.Uid);
            }
            UpdateSystemProxyState();
            UpdateStats();
        }
        // ==============================================================================
        // HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 5 (Часть 2 из 3)
        // ==============================================================================
        // Файл: MainForm.UiAndDialogs.cs (склеить 3 части по порядку в один файл)
        // Содержит: виртуальную отрисовку таблицы, сортировку, Drag & Drop строк,
        // контекстные меню (Импорт ▾, ⚙, ПКМ) и импорт/экспорт (включая URL-подписки).
        // ==============================================================================

        // ======================================================================
        // ВИРТУАЛЬНОЕ ОТОБРАЖЕНИЕ, СОРТИРОВКА И DRAG & DROP В ТАБЛИЦЕ
        // ======================================================================
        private void RefreshListView()
        {
            string filter = _edtSearch.Text.Trim().ToLowerInvariant();
            var selectedUids = new HashSet<int>(GetSelectedServers().Select(s => s.Uid));

            int? focusedUid = null;
            if (_lv.FocusedItem != null && _lv.FocusedItem.Index >= 0 && _lv.FocusedItem.Index < _visibleServers.Count)
                focusedUid = _visibleServers[_lv.FocusedItem.Index].Uid;

            int topIdx = _lv.TopItem?.Index ?? 0;

            _visibleServers = new List<ServerNode>(_servers.Count);
            foreach (var srv in _servers)
            {
                if (!string.IsNullOrEmpty(filter))
                {
                    _serverComments.TryGetValue(srv.CanonKey, out string? cmt);
                    string favTag = srv.Fav ? "⭐ fav избранное" : "";
                    string imgTag = srv.ImageOk == 1 ? "🖼 img мир картинка" : (srv.ImageOk == 2 ? "🇷🇺 img ru рф картинка" : (srv.ImageOk == 0 ? "🚫 noimg" : ""));
                    string cmtTag = !string.IsNullOrEmpty(cmt) ? $"📝 заметка комментарий {cmt}" : "";
                    string hay = $"{favTag} {imgTag} {cmtTag} {srv.Id} {srv.Type} {srv.Name} {srv.Addr} {srv.Port} {srv.Net} {srv.LocalPort} {srv.Ping} {srv.Speed}".ToLowerInvariant();
                    if (!hay.Contains(filter)) continue;
                }
                _visibleServers.Add(srv);
            }

            _lv.BeginUpdate();
            _lv.SelectedIndices.Clear();
            _lv.VirtualListSize = _visibleServers.Count;

            int focusIdx = -1;
            for (int i = 0; i < _visibleServers.Count; i++)
            {
                int uid = _visibleServers[i].Uid;
                if (selectedUids.Contains(uid))
                    _lv.SelectedIndices.Add(i);
                if (focusedUid.HasValue && uid == focusedUid.Value)
                    focusIdx = i;
            }

            if (_visibleServers.Count > 0)
            {
                if (topIdx >= 0 && topIdx < _visibleServers.Count)
                    _lv.TopItem = _lv.Items[topIdx];
                if (focusIdx >= 0)
                    _lv.Items[focusIdx].Focused = true;
            }

            _lv.EndUpdate();
            _lv.Invalidate();
            UpdateStats();
        }

        private ListViewItem BuildListViewItemForServer(ServerNode srv)
        {
            _serverComments.TryGetValue(srv.CanonKey, out string? cmt);
            bool isRun = _runningSlots.TryGetValue(srv.Uid, out var slot);
            string lPortText = isRun
                ? (slot!.IsTun ? $"🛡 [TUN] {srv.LocalPort}" : $"🟢{srv.LocalPort}")
                : srv.LocalPort.ToString();

            bool isPending = _pendingBatchTest != null && _pendingBatchTest.Profile == _currentProfile &&
                             _pendingBatchTest.Servers.Any(x => x.Uid == srv.Uid);
            bool isTst = _testingUids.Contains(srv.Uid);

            string dispPing = (isTst && _testMode == "ping") ? "Тест..."
                : (isPending && _pendingBatchTest!.Mode == "ping") ? "В очереди..."
                : srv.Ping;
            string dispSpeed = (isTst && _testMode == "speed") ? "Тест..."
                : (isPending && _pendingBatchTest!.Mode == "speed") ? "В очереди..."
                : srv.Speed;

            string imgBadge = srv.ImageOk == 1 ? "🖼 " : (srv.ImageOk == 2 ? "🇷🇺 " : (srv.ImageOk == 0 ? "🚫 " : ""));
            string dispName = (srv.Fav ? "⭐ " : "") + imgBadge + (!string.IsNullOrEmpty(cmt) ? "📝 " : "") + srv.Name;
            if (_domainRoutes.TryGetValue(srv.CanonKey, out string? domCsv) && !string.IsNullOrWhiteSpace(domCsv))
            {
                int dCnt = domCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
                dispName = $"[🎯 {dCnt}] {dispName}";
            }

            return new ListViewItem(new[]
            {
                srv.Id.ToString(), srv.Type, dispName, srv.Addr, srv.Port,
                srv.Net, lPortText, dispPing, dispSpeed
            });
        }

        private void OnLvRetrieveVirtualItem(object? sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex >= 0 && e.ItemIndex < _visibleServers.Count)
                e.Item = BuildListViewItemForServer(_visibleServers[e.ItemIndex]);
            else
                e.Item = new ListViewItem(new[] { "", "", "", "", "", "", "", "", "" });
        }

        private void OnLvDrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= _visibleServers.Count)
            {
                e.DrawDefault = true;
                return;
            }

            bool isSelected = e.Item != null && e.Item.Selected;
            Color bgColor = isSelected ? SystemColors.Highlight : _lv.BackColor;
            Color fgColor = isSelected ? SystemColors.HighlightText : _lv.ForeColor;

            using (var bgBrush = new SolidBrush(bgColor))
                e.Graphics.FillRectangle(bgBrush, e.Bounds);

            if (e.ColumnIndex == 0)
            {
                var srv = _visibleServers[e.ItemIndex];
                bool isChecked = _runningSlots.ContainsKey(srv.Uid);
                var state = isChecked
                    ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
                    : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;

                int cbY = e.Bounds.Top + Math.Max(0, (e.Bounds.Height - 14) / 2);
                CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(e.Bounds.Left + 4, cbY), state);

                var textRect = new Rectangle(e.Bounds.Left + 21, e.Bounds.Top, Math.Max(1, e.Bounds.Width - 22), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", _lv.Font, textRect, fgColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                var textRect = new Rectangle(e.Bounds.Left + 4, e.Bounds.Top, Math.Max(1, e.Bounds.Width - 6), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", _lv.Font, textRect, fgColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        private void UpdateStats()
        {
            if (InvokeRequired) { BeginInvoke(UpdateStats); return; }
            string letter = _currentProfile.Length > 0 ? _currentProfile[..1] : "О";
            string region = "—";
            var activeInProf = _runningSlots.Values.FirstOrDefault(x => x.Profile == _currentProfile);
            if (activeInProf != null)
                region = _serverGeoCache.TryGetValue(activeInProf.Server.Uid, out var geo) ? geo : "...";

            string selBadge = "";
            var sel = GetSelectedServers();
            if (sel.Count > 0)
            {
                var s = sel[0];
                string imgIcon = s.ImageOk == 1 ? "🖼" : (s.ImageOk == 2 ? "🇷🇺" : (s.ImageOk == 0 ? "🚫" : ""));
                string lastP = !string.IsNullOrEmpty(s.PingHistory)
                    ? s.PingHistory.Split(';').FirstOrDefault() ?? ""
                    : "";
                string lastS = !string.IsNullOrEmpty(s.SpeedHistory)
                    ? s.SpeedHistory.Split(';').FirstOrDefault() ?? ""
                    : "";

                var parts = new List<string>();
                if (!string.IsNullOrEmpty(imgIcon)) parts.Add(imgIcon);
                if (!string.IsNullOrEmpty(lastP)) parts.Add(lastP);
                if (!string.IsNullOrEmpty(lastS)) parts.Add(lastS);
                if (parts.Count > 0)
                    selBadge = $"[{string.Join(" ", parts)}] ";
            }

            _lblStats.Text = $"{selBadge}{letter} {region}";
        }

        private void OnServerSelectionChanged()
        {
            UpdateStats();
            var sel = GetSelectedServers();
            if (sel.Count == 0) return;

            var srv = sel[0];
            var info = new List<string> { $"#{srv.Id} «{srv.Name}»" };

            if (srv.ImageOk == 1) info.Add("🖼 Картинка: Мир ОК (1)");
            else if (srv.ImageOk == 2) info.Add("🇷🇺 Картинка: Только РФ (2)");
            else if (srv.ImageOk == 0) info.Add("🚫 Картинка: Ошибка (0)");

            if (!string.IsNullOrEmpty(srv.PingHistory))
                info.Add($"Пинги(5): {srv.PingHistory.Replace(";", ", ")}");
            if (!string.IsNullOrEmpty(srv.SpeedHistory))
                info.Add($"Скорость(5): {srv.SpeedHistory.Replace(";", ", ")}");

            if (_serverComments.TryGetValue(srv.CanonKey, out string? cmt) && !string.IsNullOrEmpty(cmt))
                info.Add($"📝 {cmt.Replace("\n", " ")}");

            SetStatus(string.Join("  |  ", info));
        }

        private async Task ToggleCheckAtRowAsync(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= _visibleServers.Count) return;
            var srv = _visibleServers[rowIdx];

            if (_runningSlots.ContainsKey(srv.Uid))
            {
                if (_isAutoRotating) StopAutoRotate();
                StopServerProxy(srv, rowIdx);
                UpdateStats();
                return;
            }

            if (_lv.SelectedIndices.Count > 1 && _lv.SelectedIndices.Contains(rowIdx))
            {
                var selectedQueue = GetSelectedServers();
                if (selectedQueue.Count > 1)
                {
                    await StartAutoRotateAsync(selectedQueue);
                    return;
                }
            }

            await StartServerProxyAsync(srv, rowIdx);
            UpdateStats();
        }

        private void OnLvColumnClick(object? sender, ColumnClickEventArgs e)
        {
            int clickedCol = e.Column + 1;
            if (_sortCol == clickedCol) _sortAsc = !_sortAsc;
            else { _sortCol = clickedCol; _sortAsc = true; }

            ApplyCurrentSort(true);
            RefreshListView();
        }

        private void ApplyCurrentSort(bool saveToDisk)
        {
            int dir = _sortAsc ? 1 : -1;
            _servers.Sort((a, b) =>
            {
                int cmp = _sortCol switch
                {
                    1 => a.Id.CompareTo(b.Id),
                    2 => string.Compare(a.Type, b.Type, StringComparison.OrdinalIgnoreCase),
                    3 => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                    4 => string.Compare(a.Addr, b.Addr, StringComparison.OrdinalIgnoreCase),
                    5 => (int.TryParse(a.Port, out int pa) ? pa : 999999).CompareTo(int.TryParse(b.Port, out int pb) ? pb : 999999),
                    6 => string.Compare(a.Net, b.Net, StringComparison.OrdinalIgnoreCase),
                    7 => a.LocalPort.CompareTo(b.LocalPort),
                    8 => ParsePingSortValue(a.Ping).CompareTo(ParsePingSortValue(b.Ping)),
                    9 => ParseSpeedSortValue(a.Speed).CompareTo(ParseSpeedSortValue(b.Speed)),
                    _ => 0
                };
                return cmp * dir;
            });

            string arrow = _sortAsc ? " ▲" : " ▼";
            for (int i = 0; i < _colHeaders.Length; i++)
                _lv.Columns[i].Text = _colHeaders[i] + ((i + 1 == _sortCol) ? arrow : "");

            if (saveToDisk)
            {
                IniHelper.Write(_configIni, "Main", "SortCol", _sortCol.ToString());
                IniHelper.Write(_configIni, "Main", "SortAsc", _sortAsc ? "1" : "0");
                SaveDatabase(_currentProfile);
            }
        }

        private static int ParsePingSortValue(string pStr)
        {
            if (pStr.Contains("Живой")) return 1;
            var m = Regex.Match(pStr, @"^(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int ms)) return ms;
            return pStr == "Таймаут" ? 888888 : 999999;
        }

        private static double ParseSpeedSortValue(string sStr)
        {
            var m = Regex.Match(sStr, @"^(\d+(?:[.,]\d+)?)");
            if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mbps))
                return -mbps;
            return (sStr.StartsWith("О-") || sStr == "Ошибка") ? 888888 : 999999;
        }

        private void OnLvMouseDoubleClick(object? sender, MouseEventArgs e)
        {
            if (e.X < 22) return;
            var hit = _lv.HitTest(e.Location);
            if (hit.Item == null) return;
            int subIdx = hit.Item.SubItems.IndexOf(hit.SubItem);
            if (subIdx == 2) ToggleSelectedFavorite();
            else _ = ChangeSelectedPortAsync();
        }

        private void OnLvMouseDown(object? sender, MouseEventArgs e)
        {
            var hit = _lv.HitTest(e.Location);
            if (hit.Item == null) return;

            if (e.Button == MouseButtons.Left && e.X < 22)
            {
                _ = ToggleCheckAtRowAsync(hit.Item.Index);
                return;
            }
            if (e.Button == MouseButtons.Left)
                _dragStartIdx = hit.Item.Index;
        }

        private void OnLvMouseMove(object? sender, MouseEventArgs e)
        {
            if (_dragStartIdx >= 0 && e.Button == MouseButtons.Left)
            {
                Cursor = Cursors.SizeNS;
                return;
            }
            Cursor = Cursors.Default;

            var hit = _lv.HitTest(e.Location);
            int hoverIdx = hit.Item?.Index ?? -1;
            if (hoverIdx == _lastHoverIdx) return;
            _lastHoverIdx = hoverIdx;

            if (hoverIdx < 0 || hoverIdx >= _visibleServers.Count)
            {
                _rowToolTip.Hide(_lv);
                return;
            }
            if (!_showHoverTip)
            {
                _rowToolTip.Hide(_lv);
                return;
            }

            var srv = _visibleServers[hoverIdx];
            var tipLines = new List<string>
            {
                $"#{srv.Id} {srv.Name} ({srv.Type} | {srv.Net})"
            };

            string imgStatusText = srv.ImageOk == 1 ? "🖼 Картинка: Скачана (1)"
                                 : (srv.ImageOk == 0 ? "🚫 Картинка: Ошибка (0)" : "🖼 Картинка: Не проверялась");
            tipLines.Add(imgStatusText);

            if (!string.IsNullOrEmpty(srv.PingHistory))
                tipLines.Add($"⏱ Пинги (последние 5): {srv.PingHistory.Replace(";", "  |  ")}");
            if (!string.IsNullOrEmpty(srv.SpeedHistory))
                tipLines.Add($"⚡ Скорость (последние 5): {srv.SpeedHistory.Replace(";", "  |  ")}");

            if (_serverComments.TryGetValue(srv.CanonKey, out string? cmt) && !string.IsNullOrEmpty(cmt))
                tipLines.Add($"📝 Заметка: {cmt}");

            // Показываем подсказку строго в правом нижнем углу таблицы (не под курсором мыши)
            int tipX = Math.Max(10, _lv.ClientSize.Width - 360);
            int tipY = Math.Max(10, _lv.ClientSize.Height - 110);
            _rowToolTip.Show(string.Join("\n", tipLines), _lv, tipX, tipY, 10000);
        }

        private void OnLvMouseUp(object? sender, MouseEventArgs e)
        {
            Cursor = Cursors.Default;
            if (e.Button == MouseButtons.Right)
            {
                ShowLvContextMenu(e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left || _dragStartIdx < 0) return;
            int fromIdx = _dragStartIdx;
            _dragStartIdx = -1;

            var hit = _lv.HitTest(e.Location);
            if (hit.Item == null || hit.Item.Index == fromIdx) return;
            if (!string.IsNullOrWhiteSpace(_edtSearch.Text))
            {
                SetStatus("Перетаскивание недоступно при активном фильтре поиска.");
                return;
            }

            if (_sortCol != 1 || !_sortAsc)
            {
                if (MessageBox.Show(
                    "Сейчас активна сортировка списка (не по №).\n\nПеремещение строки закрепит текущий порядок и перезапишет порядковые номера (№) всех серверов.\nПродолжить?",
                    "Подтверждение перенумерации", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    SetStatus("Перемещение отменено пользователем.");
                    return;
                }
            }

            int toIdx = hit.Item.Index;
            var moved = _servers[fromIdx];
            _servers.RemoveAt(fromIdx);
            _servers.Insert(toIdx, moved);

            _sortCol = 1;
            _sortAsc = true;
            IniHelper.Write(_configIni, "Main", "SortCol", "1");
            IniHelper.Write(_configIni, "Main", "SortAsc", "1");

            RenumberServers();
            ApplyCurrentSort(false);
            SaveDatabase(_currentProfile);
            RefreshListView();

            if (toIdx >= 0 && toIdx < _lv.VirtualListSize)
            {
                _lv.SelectedIndices.Clear();
                _lv.SelectedIndices.Add(toIdx);
                _lv.Items[toIdx].Focused = true;
                _lv.EnsureVisible(toIdx);
            }
            SetStatus($"Строка перемещена на позицию №{toIdx + 1} (номера пересчитаны).");
        }

        // ======================================================================
        // МЕНЮ ИМПОРТА, ДЕЙСТВИЙ (⚙) И КОНТЕКСТНОЕ МЕНЮ (ПКМ)
        // ======================================================================
        private void ShowImportMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("📋 Добавить из буфера обмена (Ctrl+V)", null, (_, _) => ImportFromClipboard());
            menu.Items.Add("🌐 Загрузить подписку по HTTP/HTTPS URL...", null, async (_, _) => await OpenSubscriptionImportAsync());
            menu.Items.Add("📄 Добавить из файла (.txt)...", null, (_, _) => ImportFromFile());
            menu.Items.Add("⚡ Импортировать живые из Hiddify (clash.db)", null, (_, _) => ImportAliveFromHiddifyDb());
            menu.Items.Add("➕ Добавить сервер вручную...", null, (_, _) => CreateNewServerManually());

            string savedSubUrl = IniHelper.Read(_configIni, "Subscriptions", _currentProfile, "").Trim();
            if (!string.IsNullOrEmpty(savedSubUrl))
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add($"🔄 Обновить подписку профиля «{_currentProfile}»", null, async (_, _) => await RefreshProfileSubscriptionAsync(_currentProfile));
            }

            menu.Show(_btnImport, new Point(0, _btnImport.Height));
        }

        private void OpenMenuEditorWindow()
        {
            using var dlg = new MenuEditorForm(_configIni);
            if (dlg.ShowDialog(this) == DialogResult.OK)
                SetStatus("🎛 Настройки порядка и видимости меню сохранены.");
        }

        private void ShowActionsMenu()
        {
            var menu = new ContextMenuStrip();
            string bgMark = _bgMonEnabled ? " [ВКЛ]" : "";
            string rBadge = _domainRoutes.Count > 0 ? $" [{_domainRoutes.Count}]" : "";

            var builders = new Dictionary<string, Func<ToolStripItem?>>
            {
                ["bg_monitor"] = () => new ToolStripMenuItem($"🩺 Фоновый мониторинг (живой пульс){bgMark}...", null, (_, _) => OpenBgMonitorWindow()),
                ["auto_failover"] = () => new ToolStripMenuItem("🛡 Автопереключение на резервный ⭐ при обрыве", null, (_, _) =>
                {
                    _autoFailover = !_autoFailover;
                    IniHelper.Write(_configIni, "Main", "AutoFailover", _autoFailover ? "1" : "0");
                    _failoverStrikes.Clear();
                    SetStatus(_autoFailover
                        ? "🛡 Автопереключение на резервный ⭐ сервер ВКЛЮЧЕНО (проверка каждые 20 сек)."
                        : "Автопереключение на резервный сервер ВЫКЛЮЧЕНО.");
                })
                { Checked = _autoFailover },
                ["bypass_ru"] = () => new ToolStripMenuItem("🇷🇺 Обход РФ (напрямую без VPN)", null, async (_, _) => await ToggleBypassRuAsync()) { Checked = _bypassRu },
                ["watchdog"] = () => new ToolStripMenuItem("📈 Тест стабильности потока (5 мин)...", null, (_, _) => OpenStreamWatchdogWindow()),
                ["ping_all"] = () => new ToolStripMenuItem("⚡ Проверить пинг всех видимых", null, async (_, _) => await StartBatchTestAsync(false, "ping")),
                ["speed_all"] = () => new ToolStripMenuItem("🚀 Тест скорости всех видимых", null, async (_, _) => await StartBatchTestAsync(false, "speed")),
                ["filter_img"] = () => new ToolStripMenuItem("🖼 Показать только с картинкой (фильтр)", null, (_, _) => { _edtSearch.Text = "img"; RefreshListView(); }),
                ["top_img"] = () => new ToolStripMenuItem("🖼 Поднять серверы с картинкой наверх списка", null, (_, _) => MoveImageOkToTop()),
                ["select_img"] = () => new ToolStripMenuItem("🖼 Выделить все, где прошла картинка", null, (_, _) => SelectAllImageOkServers()),
                ["filter_fav"] = () => new ToolStripMenuItem("⭐ Показать только избранные (фильтр)", null, (_, _) => { _edtSearch.Text = "⭐"; RefreshListView(); }),
                ["top_fav"] = () => new ToolStripMenuItem("⭐ Поднять избранные наверх списка", null, (_, _) => MoveFavoritesToTop()),
                ["sort_alpha"] = () => new ToolStripMenuItem("🔤 Сортировать по алфавиту (А → Я)", null, (_, _) => { _sortCol = 3; _sortAsc = true; ApplyCurrentSort(true); RefreshListView(); }),
                ["sort_ping"] = () => new ToolStripMenuItem("⏱ Сортировать по задержке (пинг)", null, (_, _) => { _sortCol = 8; _sortAsc = true; ApplyCurrentSort(true); RefreshListView(); }),
                ["sort_speed"] = () => new ToolStripMenuItem("⚡ Сортировать по скорости (быстрые сверху)", null, (_, _) => { _sortCol = 9; _sortAsc = true; ApplyCurrentSort(true); RefreshListView(); }),
                ["sort_id"] = () => new ToolStripMenuItem("🔢 Сортировать по порядку (№)", null, (_, _) => { _sortCol = 1; _sortAsc = true; ApplyCurrentSort(true); RefreshListView(); }),
                ["remove_dups"] = () => new ToolStripMenuItem("🧬 Удалить дубликаты в базе (с учётом параметров)", null, (_, _) => RemoveDuplicateServers()),
                ["reset_ports"] = () => new ToolStripMenuItem("🔄 Сбросить лок. порты всех строк на 3080", null, (_, _) =>
                {
                    foreach (var s in _servers) if (!_runningSlots.ContainsKey(s.Uid)) s.LocalPort = 3080;
                    SaveDatabase(_currentProfile);
                    RefreshListView();
                    SetStatus("Локальные порты неактивных серверов сброшены на 3080.");
                }),
                ["stop_all"] = () => new ToolStripMenuItem("🛑 Остановить все активные прокси", null, (_, _) =>
                {
                    if (_isAutoRotating) StopAutoRotate();
                    foreach (var s in _servers) if (_runningSlots.ContainsKey(s.Uid)) StopServerProxy(s);
                    RefreshListView();
                    SetStatus("Все активные прокси в текущем профиле остановлены.");
                }),
                ["all_routes"] = () => new ToolStripMenuItem($"🎯 Привязанные домены (routes.ini){rBadge}...", null, (_, _) => OpenAllDomainRoutesWindow()),
                ["update_geo"] = () => new ToolStripMenuItem("🌍 Скачать / обновить базы GeoIP и GeoSite", null, async (_, _) =>
                {
                    int? activePort = _runningSlots.Values.FirstOrDefault()?.LocalPort;
                    await GeoDatabaseUpdater.UpdateGeoDatabasesAsync(this, _configIni, _xrayPath, _singBoxPath, activePort, SetStatus);
                }),
                ["open_db"] = () => new ToolStripMenuItem("📂 Открыть файл базы текущего профиля", null, (_, _) => Process.Start("notepad.exe", GetProfileDbPath(_currentProfile))),
                ["open_ini"] = () => new ToolStripMenuItem("⚙ Открыть настройки (multi_config.ini)", null, (_, _) => Process.Start("notepad.exe", _configIni))
            };

            var layout = MenuLayoutManager.LoadLayout(_configIni, "ActionsMenu", MenuLayoutManager.GetDefaultActionsMenu());
            foreach (var cfg in layout)
            {
                if (!cfg.Visible) continue;
                if (builders.TryGetValue(cfg.Id, out var fn) && fn() is ToolStripItem item)
                    menu.Items.Add(item);
            }

            if (_isAutoRotating)
                menu.Items.Add("⏹ Остановить авто-ротацию серверов [Esc]", null, (_, _) => StopAutoRotate());
            if (_isTesting || _pendingBatchTest != null)
                menu.Items.Add("⏹ Остановить текущее тестирование [Esc]", null, (_, _) => RequestStopTest());

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("🎛 Настроить порядок и видимость меню...", null, (_, _) => OpenMenuEditorWindow());
            menu.Show(_btnActions, new Point(0, _btnActions.Height));
        }

        private void ShowLvContextMenu(Point pt)
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;
            var srv = selected[0];

            bool isRun = _runningSlots.ContainsKey(srv.Uid);
            int selCount = selected.Count;
            bool hasAnyFav = selected.Any(s => s.Fav);

            string runLabel = isRun
                ? $"⏹ Остановить прокси ({srv.LocalPort})"
                : (selCount > 1 ? $"🔄 Запустить авто-ротацию ({selCount} шт. по {_autoRotateIntervalSec}с)" : $"▶ Запустить прокси ({srv.LocalPort})");
            string tunerLabel = selCount > 1 ? $"🛠 Массовый тюнинг ссылок (выбранных: {selCount})..." : "🛠 Быстрый тюнинг / Текст ссылки...";

            var builders = new Dictionary<string, Func<ToolStripItem?>>
            {
                ["toggle_proxy"] = () => new ToolStripMenuItem(runLabel, null, async (_, _) => await ToggleSelectedProxiesAsync(!isRun)),
                ["toggle_fav"] = () => new ToolStripMenuItem(srv.Fav ? "☆ Убрать из избранного" : "⭐ Добавить в избранное", null, (_, _) => ToggleSelectedFavorite()),
                ["clear_fav_sel"] = () => (hasAnyFav && selCount > 1) ? new ToolStripMenuItem($"☆ Убрать избранное у всех выделенных ({selCount})", null, (_, _) => ClearSelectedFavorites()) : null,
                ["transfer_prof"] = () => _profileList.Count > 1 ? new ToolStripMenuItem("📦 Перенести выбранные в профиль...", null, (_, _) => OpenTransferToProfileWindow()) : null,
                ["comment"] = () => new ToolStripMenuItem(_serverComments.ContainsKey(srv.CanonKey) ? "📝 Изменить / удалить заметку..." : "💬 Добавить заметку...", null, (_, _) => OpenServerCommentWindow(srv)),
                ["change_port"] = () => new ToolStripMenuItem("🔧 Изменить локальный порт...", null, async (_, _) => await ChangeSelectedPortAsync()),
                ["domain_route"] = () => new ToolStripMenuItem("🎯 Назначить сайты на этот сервер...", null, (_, _) => OpenDomainRouteWindow(srv)),
                ["move_pos"] = () => new ToolStripMenuItem("🔢 Задать порядковый номер (№)...", null, (_, _) => MoveSelectedToPosition()),
                ["edit_fields"] = () => new ToolStripMenuItem("📝 Редактировать параметры сервера (по полям)...", null, (_, _) => OpenServerEditorWindow()),
                ["link_tuner"] = () => new ToolStripMenuItem(tunerLabel, null, (_, _) => OpenLinkTunerWindow()),
                ["img_check"] = () => new ToolStripMenuItem("🖼 Проверить картинкой из сети (без кэша)...", null, (_, _) => OpenImagePreviewWindow()),
                ["watchdog"] = () => new ToolStripMenuItem("📈 Тест стабильности потока (5 мин)...", null, (_, _) => OpenStreamWatchdogWindow()),
                ["test_ping"] = () => new ToolStripMenuItem($"⚡ Тест задержки (выбранных: {selCount})", null, async (_, _) => await StartBatchTestAsync(true, "ping")),
                ["retry_insecure"] = () => new ToolStripMenuItem("🔓 Дожать таймауты с allowInsecure=1", null, async (_, _) => await RetryTimeoutsWithInsecureAsync()),
                ["test_speed"] = () => new ToolStripMenuItem($"🚀 Тест скорости скачивания (выбранных: {selCount})", null, async (_, _) => await StartBatchTestAsync(true, "speed")),
                ["clear_metrics"] = () => new ToolStripMenuItem("🧹 Очистить результаты пинга и скорости (выбранных)", null, (_, _) => ClearSelectedMetrics()),
                ["export_sub"] = () =>
                {
                    var expMenu = new ToolStripMenuItem("📤 Экспортировать конфигурацию");
                    expMenu.DropDownItems.Add("📋 Копировать ссылку в буфер (Ctrl+C)", null, (_, _) => ExportSelectedToClipboard(false));
                    expMenu.DropDownItems.Add("✨ Копировать с добавлением/коррекцией extra (для xhttp)", null, (_, _) => ExportSelectedToClipboard(true));
                    expMenu.DropDownItems.Add("💾 Сохранить выбранные в отдельный .txt...", null, (_, _) => ExportSelectedToFile());
                    return expMenu;
                },
                ["remove_dups"] = () => new ToolStripMenuItem("🧬 Удалить дубликаты во всей базе (сохраняя extra и др.)", null, (_, _) => RemoveDuplicateServers()),
                ["del_timeouts"] = () => new ToolStripMenuItem("🧹 Удалить из выбранных с таймаутом", null, (_, _) => DeleteSelectedTimeouts()),
                ["del_selected"] = () => new ToolStripMenuItem($"🗑 Удалить выбранные ({selCount}) [Del]", null, (_, _) => DeleteSelected())
            };

            var menu = new ContextMenuStrip();
            if (_isAutoRotating)
                menu.Items.Add("⏹ Остановить авто-ротацию серверов [Esc]", null, (_, _) => StopAutoRotate());
            if (_isTesting || _pendingBatchTest != null)
                menu.Items.Add("⏹ Остановить текущее тестирование [Esc]", null, (_, _) => RequestStopTest());
            if (_isAutoRotating || _isTesting || _pendingBatchTest != null)
                menu.Items.Add(new ToolStripSeparator());

            var layout = MenuLayoutManager.LoadLayout(_configIni, "ContextMenu", MenuLayoutManager.GetDefaultContextMenu());
            foreach (var cfg in layout)
            {
                if (!cfg.Visible) continue;
                if (builders.TryGetValue(cfg.Id, out var fn) && fn() is ToolStripItem item)
                    menu.Items.Add(item);
            }

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("🎛 Настроить порядок и видимость меню...", null, (_, _) => OpenMenuEditorWindow());
            menu.Show(_lv, pt);
        }

        // ======================================================================
        // ИМПОРТ / ЭКСПОРТ, УПРАВЛЕНИЕ СПИСКОМ И ИЗБРАННЫМ
        // ======================================================================
        private void ImportFromClipboard()
        {
            string txt = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(txt)) { MessageBox.Show("Буфер обмена пуст.", "Импорт", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            int added = AddLinksToDatabase(txt);
            SetStatus(added > 0 ? $"[{_currentProfile}] Добавлено серверов из буфера: {added}" : "Подходящих ссылок в буфере обмена не найдено.");
        }

        private void ImportFromFile()
        {
            using var dlg = new OpenFileDialog { InitialDirectory = _appDir, Filter = "Текстовые файлы (*.txt;*.conf)|*.txt;*.conf|Все файлы (*.*)|*.*" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            int added = AddLinksToDatabase(File.ReadAllText(dlg.FileName, Encoding.UTF8));
            SetStatus(added > 0 ? $"[{_currentProfile}] Добавлено серверов из файла: {added}" : "Подходящих ссылок в файле не найдено.");
        }

        private void ImportAliveFromHiddifyDb()
        {
            string dataDir = IniHelper.Read(_configIni, "Main", "HiddifyDataDir", "").Trim();
            if (string.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir))
            {
                string defaultDir = @"k:\L\Hiddify\data\data";
                if (Directory.Exists(defaultDir))
                {
                    dataDir = defaultDir;
                }
                else
                {
                    using var fbd = new FolderBrowserDialog
                    {
                        Description = "Укажите папку данных Hiddify (где лежат clash.db и current-config.json)"
                    };
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    dataDir = fbd.SelectedPath;
                }
                IniHelper.Write(_configIni, "Main", "HiddifyDataDir", dataDir);
            }

            string clashDb = Path.Combine(dataDir, "clash.db");
            string curCfg = Path.Combine(dataDir, "current-config.json");
            string origTxt = Path.Combine(_appDir, "orig.txt");

            int defLimit = IniHelper.ReadInt(_configIni, "Main", "HiddifyImportLimit", 50);
            string rawLimit = ShowInputDialog("Импорт из Hiddify (clash.db)", "Сколько самых быстрых живых серверов забрать? (0 — все):", defLimit.ToString());
            if (string.IsNullOrWhiteSpace(rawLimit)) return;
            if (!int.TryParse(rawLimit.Trim(), out int maxLinks) || maxLinks < 0) maxLinks = 50;
            IniHelper.Write(_configIni, "Main", "HiddifyImportLimit", maxLinks.ToString());
            if (maxLinks == 0) maxLinks = int.MaxValue;

            try
            {
                var (links, aliveInDb, matchedOrig) = HiddifyDbImporter.ExtractAliveLinks(clashDb, curCfg, origTxt, maxLinks: maxLinks);
                if (links.Count == 0)

                {
                    MessageBox.Show(this, "В базе clash.db не найдено живых серверов (delay < 65535).", "Импорт из Hiddify", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                int added = AddLinksToDatabase(string.Join("\r\n", links));
                SetStatus($"⚡ Hiddify (clash.db): найдено {aliveInDb} живых, добавлено новых: {added} (оригиналов: {matchedOrig})");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Ошибка импорта из Hiddify:\n{ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private int AddLinksToDatabase(string rawText, string? targetProfile = null)
        {
            string prof = targetProfile ?? _currentProfile;
            if (!_profileCache.ContainsKey(prof))
                _profileCache[prof] = new ProfileCacheEntry { Servers = LoadDatabaseFromFile(prof) };

            var targetList = prof == _currentProfile ? _servers : _profileCache[prof].Servers;

            rawText = rawText.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(rawText)) return 0;

            if (!rawText.Contains("://") && Regex.IsMatch(rawText, @"^[A-Za-z0-9+/=\r\n]+$"))
            {
                string dec = ProxyUriParser.DecodeBase64Utf8(Regex.Replace(rawText, @"\s+", ""));
                if (dec.Contains("://")) rawText = dec;
            }

            var mergedLines = new List<string>();
            foreach (var rawLn in rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string ln = rawLn.Trim();
                if (string.IsNullOrEmpty(ln) || ln.StartsWith("#")) continue;
                if (mergedLines.Count > 0 && !Regex.IsMatch(ln, @"^[a-zA-Z0-9+.-]+://"))
                {
                    string prev = mergedLines[^1];
                    if ((prev.Contains("extra=") && !prev.Contains("}")) || prev.EndsWith("&") || prev.EndsWith("="))
                    {
                        mergedLines[^1] = prev + ln;
                        continue;
                    }
                }
                mergedLines.Add(ln);
            }

            var existingKeys = new HashSet<string>(targetList.Select(s => s.CanonKey));
            int added = 0;

            foreach (var rawLine in mergedLines)
            {
                string line = ProxyUriParser.CleanUri(rawLine);
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                if (!Regex.IsMatch(line, @"^(vless|vmess|trojan|ss|ssr|hy2|hysteria2|tuic|wireguard)://", RegexOptions.IgnoreCase)) continue;

                string fixedUri = ProxyUriParser.NormalizeAndAuditUri(line);
                string cKey = ProxyUriParser.GetCanonicalProxyKey(fixedUri, _transportOpts);
                if (!existingKeys.Add(cKey)) continue;

                var sum = ProxyUriParser.ParseSummary(fixedUri, _transportOpts);
                targetList.Add(new ServerNode
                {
                    Uid = _nextUniqueId++,
                    Profile = prof,
                    Id = targetList.Count + 1,
                    Uri = fixedUri,
                    CanonKey = cKey,
                    Name = sum.name,
                    Type = sum.type,
                    Addr = sum.addr,
                    Port = sum.port,
                    Net = sum.net,
                    Insecure = sum.insecure,
                    LocalPort = 3080
                });
                added++;
            }

            if (added > 0)
            {
                for (int i = 0; i < targetList.Count; i++) targetList[i].Id = i + 1;
                if (prof == _currentProfile)
                {
                    ApplyCurrentSort(false);
                    RefreshListView();
                }
                SaveDatabase(prof);
            }
            return added;
        }
        // ==============================================================================
        // HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 5 (Часть 3 из 3)
        // ==============================================================================
        // Файл: MainForm.UiAndDialogs.cs (вклеить в самый конец после 2_3)
        // Содержит: экспорт, управление избранным и позициями, вызовы вынесенных
        // диалоговых окон (LinkTunerForm, BgMonitorForm, DomainRouteForm,
        // AllDomainRoutesForm, ProfileTransferForm, ServerCommentForm,
        // SubscriptionImportForm), управление профилями и геометрией окна.
        // ==============================================================================

        private void ExportSelectedToClipboard(bool addExtra)
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            var links = selected.Select(srv =>
            {
                string u = addExtra ? ProxyUriParser.InjectXhttpExtra(srv.Uri) : srv.Uri;
                return ProxyUriParser.PrepareUriForExternalExport(u);
            }).ToList();
            Clipboard.SetText(string.Join("\r\n", links));
            SetStatus($"Скопировано ссылок в буфер обмена: {links.Count}");
        }

        private void ExportSelectedToFile()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            var links = selected.Select(srv => ProxyUriParser.PrepareUriForExternalExport(srv.Uri)).ToList();

            using var dlg = new SaveFileDialog
            {
                InitialDirectory = _appDir,
                FileName = "exported_nodes.txt",
                Filter = "Текстовые файлы (*.txt)|*.txt"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                File.WriteAllLines(dlg.FileName, links, Encoding.UTF8);
                SetStatus($"Сохранено ссылок в файл: {links.Count}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка записи файла: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task ToggleSelectedProxiesAsync(bool enable)
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            if (enable)
            {
                if (selected.Count > 1)
                {
                    await StartAutoRotateAsync(selected);
                }
                else
                {
                    await StartServerProxyAsync(selected[0]);
                    UpdateStats();
                }
            }
            else
            {
                if (_isAutoRotating) StopAutoRotate();
                foreach (var srv in selected)
                    StopServerProxy(srv);
                UpdateStats();
            }
        }

        private void ToggleSelectedFavorite()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;
            bool newState = !selected[0].Fav;

            foreach (var srv in selected)
                srv.Fav = newState;

            SaveDatabase(_currentProfile);
            RefreshListView();
            SetStatus(newState ? $"⭐ Добавлено в избранное: {selected.Count}" : $"☆ Убрано из избранного: {selected.Count}");
        }

        private void ClearSelectedFavorites()
        {
            var selected = GetSelectedServers();
            int cnt = 0;
            foreach (var srv in selected)
            {
                if (srv.Fav)
                {
                    srv.Fav = false;
                    cnt++;
                }
            }
            if (cnt > 0)
            {
                SaveDatabase(_currentProfile);
                RefreshListView();
                SetStatus($"☆ Убрано из избранного: {cnt} шт.");
            }
        }

        private void MoveImageOkToTop()
        {
            var foreignServers = _servers.Where(s => s.ImageOk == 1).ToList();
            var ruServers = _servers.Where(s => s.ImageOk == 2).ToList();
            if (foreignServers.Count == 0 && ruServers.Count == 0)
            {
                SetStatus("В текущем профиле нет серверов, прошедших проверку картинкой (🖼 / 🇷🇺).");
                return;
            }
            _servers = foreignServers
                .Concat(ruServers)
                .Concat(_servers.Where(s => s.ImageOk != 1 && s.ImageOk != 2))
                .ToList();
            _profileCache[_currentProfile].Servers = _servers;
            _sortCol = 1;
            _sortAsc = true;
            RenumberServers();
            ApplyCurrentSort(true);
            RefreshListView();
            SetStatus($"🖼 Подняты наверх: 🌍 Мир — {foreignServers.Count} шт., 🇷🇺 РФ — {ruServers.Count} шт.");
        }

        private void SelectAllImageOkServers()
        {
            _lv.BeginUpdate();
            _lv.SelectedIndices.Clear();
            int count = 0;
            for (int i = 0; i < _visibleServers.Count; i++)
            {
                if (_visibleServers[i].ImageOk == 1 || _visibleServers[i].ImageOk == 2)
                {
                    _lv.SelectedIndices.Add(i);
                    count++;
                }
            }
            _lv.EndUpdate();

            if (count > 0)
            {
                _lv.Focus();
                SetStatus($"🖼 Выделено серверов с подтверждённой картинкой: {count} шт.");
            }
            else
            {
                SetStatus("В текущем списке нет серверов, прошедших проверку картинкой (🖼).");
            }
        }

        private void MoveFavoritesToTop()
        {
            var favs = _servers.Where(s => s.Fav).ToList();
            if (favs.Count == 0) { SetStatus("В текущем профиле нет серверов со звёздочкой ⭐."); return; }
            _servers = favs.Concat(_servers.Where(s => !s.Fav)).ToList();
            _profileCache[_currentProfile].Servers = _servers;
            _sortCol = 1; _sortAsc = true;
            RenumberServers();
            ApplyCurrentSort(true);
            RefreshListView();
            SetStatus($"⭐ Избранные серверы ({favs.Count} шт.) подняты наверх списка.");
        }

        private void ClearSelectedMetrics()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            foreach (var srv in selected)
            {
                srv.Ping = "—";
                srv.Speed = "—";
                srv.PingHistory = "";
                srv.SpeedHistory = "";
                srv.ImageOk = -1;
                InvalidateServerRow(srv.Uid);
            }
            SaveDatabase(_currentProfile);
            SetStatus($"Очищены результаты пинга и скорости для записей: {selected.Count}");
        }

        private void RemoveDuplicateServers()
        {
            var seen = new HashSet<string>(_servers.Where(s => _runningSlots.ContainsKey(s.Uid)).Select(s => s.CanonKey));
            var res = new List<ServerNode>();
            int removed = 0;

            foreach (var s in _servers)
            {
                if (_runningSlots.ContainsKey(s.Uid)) { res.Add(s); continue; }
                if (!seen.Add(s.CanonKey)) { removed++; continue; }
                res.Add(s);
            }
            if (removed == 0) { SetStatus("Дубликатов не найдено (узлы с разными параметрами extra/pbk/sid сохранены)."); return; }
            _servers = res;
            _profileCache[_currentProfile].Servers = _servers;
            RenumberServers();
            SaveDatabase(_currentProfile);
            RefreshListView();
            SetStatus($"Удалено дубликатов: {removed} (уникальные конфигурации сохранены, № пересчитаны).");
        }

        private async Task ChangeSelectedPortAsync()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            string input = ShowInputDialog("Локальный порт", "Введите локальный порт (1024–65535) для выбранных серверов:", selected[0].LocalPort.ToString());
            if (!int.TryParse(input, out int newPort) || newPort < 1024 || newPort > 65535) return;

            foreach (var srv in selected)
            {
                bool wasRun = _runningSlots.ContainsKey(srv.Uid);
                if (wasRun) StopServerProxy(srv);
                srv.LocalPort = newPort;
                InvalidateServerRow(srv.Uid);
                if (wasRun)
                    await StartServerProxyAsync(srv);
            }
            SaveDatabase(_currentProfile);
            UpdateStats();
            SetStatus($"Установлен локальный порт: {newPort}");
        }

        private void MoveSelectedToPosition()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0 || _servers.Count == 0) return;

            string input = ShowInputDialog("Задать порядковый номер (№)",
                $"Введите новый порядковый номер (от 1 до {_servers.Count}):\nВыбранные строки встанут на эту позицию в общей базе.", "1");
            if (!int.TryParse(input, out int targetPos) || targetPos < 1 || targetPos > _servers.Count) return;

            if (selected.Count > 1 || _sortCol != 1 || !_sortAsc)
            {
                if (MessageBox.Show(
                    $"Массовое изменение порядка ({selected.Count} шт.) на позицию №{targetPos}.\n\nПорядковые номера (№) серверов в текущем профиле будут перезаписаны. Продолжить?",
                    "Подтверждение перенумерации", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    SetStatus("Перемещение и перенумерация отменены пользователем.");
                    return;
                }
            }

            var selectedUids = selected.Select(s => s.Uid).ToHashSet();
            var moving = _servers.Where(s => selectedUids.Contains(s.Uid)).ToList();
            var remaining = _servers.Where(s => !selectedUids.Contains(s.Uid)).ToList();

            int insertIdx = Math.Min(targetPos - 1, remaining.Count);
            remaining.InsertRange(insertIdx, moving);

            _servers = remaining;
            _profileCache[_currentProfile].Servers = _servers;
            _sortCol = 1;
            _sortAsc = true;
            IniHelper.Write(_configIni, "Main", "SortCol", "1");
            IniHelper.Write(_configIni, "Main", "SortAsc", "1");

            RenumberServers();
            ApplyCurrentSort(false);
            SaveDatabase(_currentProfile);
            RefreshListView();
            SetStatus($"Перемещено строк: {moving.Count} на позицию №{insertIdx + 1} (база пересчитана).");
        }

        private void DeleteSelected()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            if (MessageBox.Show($"Удалить выбранные серверы ({selected.Count} шт.) из базы?", "Подтверждение удаления", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var toDelUids = selected.Select(s => s.Uid).ToHashSet();
            foreach (var s in _servers.Where(x => toDelUids.Contains(x.Uid) && _runningSlots.ContainsKey(x.Uid)))
                StopServerProxy(s);

            _servers = _servers.Where(x => !toDelUids.Contains(x.Uid)).ToList();
            _profileCache[_currentProfile].Servers = _servers;
            RenumberServers();
            SaveDatabase(_currentProfile);
            RefreshListView();
            SetStatus($"Удалено записей: {selected.Count} (порядковые номера пересчитаны).");
        }

        private async Task RetryTimeoutsWithInsecureAsync()
        {
            if (_isTesting)
            {
                SetStatus("Дождитесь окончания текущего теста или нажмите Esc.");
                return;
            }

            var selected = GetSelectedServers();
            var candidates = new List<(ServerNode Server, string OrigUri)>();

            foreach (var srv in selected)
            {
                if (_runningSlots.ContainsKey(srv.Uid) || srv.Insecure) continue;
                string pStr = srv.Ping.Trim();
                if (pStr != "Таймаут" && pStr != "—" && pStr != "Ошибка" && pStr != "Прерван") continue;

                var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts);
                if (p == null || p.Security != "tls") continue;

                string origUri = srv.Uri;
                string newUri = ProxyUriParser.SetOrRemoveUriParam(origUri, "allowInsecure", "1");
                if (newUri == origUri) continue;

                srv.Uri = newUri;
                srv.Insecure = true;
                candidates.Add((srv, origUri));
            }

            if (candidates.Count == 0)
            {
                SetStatus("Среди выбранных нет TLS-серверов с таймаутом без allowInsecure=1.");
                return;
            }

            await ExecuteBatchTargetsAsync(candidates.Select(x => x.Server).ToList(), _currentProfile, "ping");

            int revived = 0;
            foreach (var (srv, origUri) in candidates)
            {
                bool isAlive = srv.Ping.Contains("мс") || srv.Ping.Contains("Живой");
                if (isAlive)
                {
                    srv.CanonKey = ProxyUriParser.GetCanonicalProxyKey(srv.Uri, _transportOpts);
                    var sum = ProxyUriParser.ParseSummary(srv.Uri, _transportOpts);
                    srv.Net = sum.net;
                    srv.Insecure = sum.insecure;
                    revived++;
                }
                else
                {
                    // Если сервер не ожил — возвращаем его исходную ссылку без изменений
                    srv.Uri = origUri;
                    srv.Insecure = false;
                }
                InvalidateServerRow(srv.Uid);
            }

            SaveDatabase(_currentProfile);

            var aliveServers = candidates
                .Where(x => x.Server.Ping.Contains("мс") || x.Server.Ping.Contains("Живой"))
                .Select(x => x.Server)
                .ToList();

            if (aliveServers.Count == 0)
            {
                SetStatus($"🔓 Проверка с allowInsecure=1 завершена: ни один из {candidates.Count} серверов не ответил.");
                return;
            }

            bool runSpeed = aliveServers.Count <= 10;
            if (!runSpeed)
            {
                runSpeed = MessageBox.Show(this,
                    $"Оживлено серверов: {aliveServers.Count} из {candidates.Count}.\nЗапустить для них тест скорости скачивания?",
                    "Проверка скорости", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            }

            if (runSpeed)
            {
                SetStatus($"🔓 Оживлено {aliveServers.Count} шт. Запуск теста скорости...");
                await ExecuteBatchTargetsAsync(aliveServers, _currentProfile, "speed");
                SetStatus($"🔓 Готово! Оживлено с allowInsecure=1 и проверено по скорости: {aliveServers.Count} из {candidates.Count}.");
            }
            else
            {
                SetStatus($"🔓 Проверка с allowInsecure=1 завершена: оживлено серверов — {aliveServers.Count} из {candidates.Count}.");
            }
        }

        private void DeleteSelectedTimeouts()
        {
            var selected = GetSelectedServers();
            var toDelUids = selected.Where(s => !_runningSlots.ContainsKey(s.Uid) && s.Ping.Trim() == "Таймаут")
                                    .Select(s => s.Uid)
                                    .ToHashSet();

            if (toDelUids.Count == 0)
            {
                SetStatus("Среди выбранных строк нет записей со статусом «Таймаут».");
                return;
            }

            if (MessageBox.Show($"Удалить из выбранных серверы со статусом «Таймаут» ({toDelUids.Count} шт.)?", "Очистка таймаутов", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _servers = _servers.Where(x => !toDelUids.Contains(x.Uid)).ToList();
            _profileCache[_currentProfile].Servers = _servers;
            RenumberServers();
            SaveDatabase(_currentProfile);
            RefreshListView();
            SetStatus($"Удалено записей с таймаутом из выбранных: {toDelUids.Count} (номера пересчитаны).");
        }

        // ======================================================================
        // ВЫЗОВЫ ВЫНЕСЕННЫХ ДИАЛОГОВЫХ ОКОН
        // ======================================================================
        private async void OpenServerEditorWindow()
        {
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;
            var srv = selected[0];

            using var dlg = new ServerEditorForm(srv);
            if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.ResultUri)) return;

            string newUri = dlg.ResultUri;
            if (!dlg.IsCopyMode)
            {
                bool wasRun = _runningSlots.ContainsKey(srv.Uid);
                if (wasRun) StopServerProxy(srv);

                srv.Uri = newUri;
                srv.CanonKey = ProxyUriParser.GetCanonicalProxyKey(newUri, _transportOpts);
                var sum = ProxyUriParser.ParseSummary(newUri, _transportOpts);
                srv.Name = sum.name; srv.Type = sum.type; srv.Addr = sum.addr;
                srv.Port = sum.port; srv.Net = sum.net; srv.Insecure = sum.insecure;

                SaveDatabase(_currentProfile);
                RefreshListView();
                if (wasRun) await StartServerProxyAsync(srv);
                SetStatus($"Параметры сервера #{srv.Id} «{srv.Name}» обновлены.");
            }
            else
            {
                var sum = ProxyUriParser.ParseSummary(newUri, _transportOpts);
                _servers.Add(new ServerNode
                {
                    Uid = _nextUniqueId++,
                    Profile = _currentProfile,
                    Id = _servers.Count + 1,
                    Uri = newUri,
                    CanonKey = ProxyUriParser.GetCanonicalProxyKey(newUri, _transportOpts),
                    Name = sum.name + " [Копия]",
                    Type = sum.type,
                    Addr = sum.addr,
                    Port = sum.port,
                    Net = sum.net,
                    Insecure = sum.insecure,
                    LocalPort = srv.LocalPort,
                    Fav = srv.Fav
                });
                RenumberServers();
                SaveDatabase(_currentProfile);
                RefreshListView();
                SetStatus($"Создана копия сервера «{sum.name}».");
            }
        }

        private void CreateNewServerManually()
        {
            var dummyNode = new ServerNode
            {
                Uid = 0,
                Profile = _currentProfile,
                Id = _servers.Count + 1,
                Name = "Новый сервер",
                Uri = $"vless://{Guid.NewGuid()}@127.0.0.1:443?encryption=none&security=reality&fp=chrome&type=tcp#Новый сервер",
                LocalPort = 3080
            };

            using var dlg = new ServerEditorForm(dummyNode, isNew: true);
            if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.ResultUri)) return;

            int added = AddLinksToDatabase(dlg.ResultUri);
            if (added > 0)
                SetStatus($"➕ Создан и добавлен новый сервер в профиль «{_currentProfile}».");
            else
                SetStatus("Сервер с такими параметрами уже существует в базе.");
        }

        private async void OpenLinkTunerWindow()
        {
            var selectedSrvs = GetSelectedServers();
            if (selectedSrvs.Count == 0) return;

            using var dlg = new LinkTunerForm(selectedSrvs);
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Results.Count == 0) return;

            if (!dlg.IsCopyMode)
            {
                var toRestart = new List<ServerNode>();
                foreach (var (s, newUri) in dlg.Results)
                {
                    bool wasRun = _runningSlots.ContainsKey(s.Uid);
                    if (wasRun) { StopServerProxy(s); toRestart.Add(s); }

                    s.Uri = newUri;
                    s.CanonKey = ProxyUriParser.GetCanonicalProxyKey(newUri, _transportOpts);
                    var sum = ProxyUriParser.ParseSummary(newUri, _transportOpts);
                    s.Name = sum.name; s.Type = sum.type; s.Addr = sum.addr;
                    s.Port = sum.port; s.Net = sum.net; s.Insecure = sum.insecure;
                }

                SaveDatabase(_currentProfile);
                RefreshListView();
                foreach (var s in toRestart) await StartServerProxyAsync(s);
                SetStatus($"Обновлено ссылок: {dlg.Results.Count}");
            }
            else
            {
                foreach (var (s, newUri) in dlg.Results)
                {
                    var sum = ProxyUriParser.ParseSummary(newUri, _transportOpts);
                    _servers.Add(new ServerNode
                    {
                        Uid = _nextUniqueId++,
                        Profile = _currentProfile,
                        Id = _servers.Count + 1,
                        Uri = newUri,
                        CanonKey = ProxyUriParser.GetCanonicalProxyKey(newUri, _transportOpts),
                        Name = sum.name + " [Тюнинг]",
                        Type = sum.type,
                        Addr = sum.addr,
                        Port = sum.port,
                        Net = sum.net,
                        Insecure = sum.insecure,
                        LocalPort = s.LocalPort,
                        Fav = s.Fav
                    });
                }

                RenumberServers();
                SaveDatabase(_currentProfile);
                RefreshListView();
                SetStatus($"Создано копий с тюнингом: {dlg.Results.Count} шт.");
            }
        }

        private void OpenBgMonitorWindow()
        {
            var curSettings = new BgMonitorSettings
            {
                Enabled = _bgMonEnabled,
                TargetProfile = _bgMonProfile,
                BatchSize = _bgMonBatchSize,
                IntervalSec = _bgMonIntervalSec,
                TimeoutMs = _bgMonTimeoutMs,
                Filter = _bgMonFilter,
                NoDigits = _bgMonNoDigits
            };

            using var dlg = new BgMonitorForm(curSettings, _profileList);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            var s = dlg.Settings;
            _bgMonEnabled = s.Enabled;
            _bgMonProfile = s.TargetProfile;
            _bgMonBatchSize = s.BatchSize;
            _bgMonIntervalSec = s.IntervalSec;
            _bgMonTimeoutMs = s.TimeoutMs;
            _bgMonFilter = s.Filter;
            _bgMonNoDigits = s.NoDigits;

            IniHelper.Write(_configIni, "BgMonitor", "Enabled", _bgMonEnabled ? "1" : "0");
            IniHelper.Write(_configIni, "BgMonitor", "TargetProfile", _bgMonProfile);
            IniHelper.Write(_configIni, "BgMonitor", "BatchSize", _bgMonBatchSize.ToString());
            IniHelper.Write(_configIni, "BgMonitor", "IntervalSec", _bgMonIntervalSec.ToString());
            IniHelper.Write(_configIni, "BgMonitor", "TimeoutMs", _bgMonTimeoutMs.ToString());
            IniHelper.Write(_configIni, "BgMonitor", "Filter", _bgMonFilter.ToString());
            IniHelper.Write(_configIni, "BgMonitor", "NoDigits", _bgMonNoDigits ? "1" : "0");

            _bgMonNextRun = dlg.RunImmediately ? DateTime.MinValue : DateTime.Now.AddSeconds(_bgMonIntervalSec);
            SetStatus(_bgMonEnabled
                ? $"Фоновый мониторинг ВКЛ: по {_bgMonBatchSize} шт. каждые {_bgMonIntervalSec} сек."
                : "Фоновый мониторинг ВЫКЛ.");
        }

        // ======================================================================
        // ПРИВЯЗКА ДОМЕНОВ (routes.ini) И ЗАМЕТКИ (comments.ini)
        // ======================================================================
        private void LoadDomainRoutes()
        {
            _domainRoutes.Clear();
            if (!File.Exists(_routesIni) || new FileInfo(_routesIni).Length <= 4) return;

            var hashMap = _profileCache.Values.SelectMany(e => e.Servers)
                .GroupBy(s => SystemUtils.CalcCrc32(s.CanonKey))
                .ToDictionary(g => g.Key, g => g.First().CanonKey);

            foreach (var kv in IniHelper.ReadSection(_routesIni, "Routes"))
            {
                string canon = hashMap.TryGetValue(kv.Key, out var c) ? c : kv.Key;
                _domainRoutes[canon] = kv.Value;
            }
        }

        private List<DomainRouteItem> GetActiveDomainRouteItems()
        {
            var res = new List<DomainRouteItem>();
            if (_domainRoutes.Count == 0) return res;

            var byKey = _profileCache.Values.SelectMany(e => e.Servers)
                .GroupBy(s => s.CanonKey)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var kv in _domainRoutes)
            {
                if (!byKey.TryGetValue(kv.Key, out var srv) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                var doms = kv.Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts);
                if (p != null && doms.Count > 0)
                    res.Add(new DomainRouteItem { Server = srv, Params = p, Domains = doms });
            }
            return res;
        }

        private async void OpenDomainRouteWindow(ServerNode srv)
        {
            _domainRoutes.TryGetValue(srv.CanonKey, out string? curCsv);
            using var dlg = new DomainRouteForm(srv, curCsv);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            string routeId = SystemUtils.CalcCrc32(srv.CanonKey);
            if (!dlg.IsCleared && dlg.CleanedDomains.Count > 0)
            {
                string csv = string.Join(",", dlg.CleanedDomains);
                _domainRoutes[srv.CanonKey] = csv;
                IniHelper.Write(_routesIni, "Routes", routeId, csv);
                SetStatus($"Назначено доменов ({dlg.CleanedDomains.Count}) на сервер «{srv.Name}».");
            }
            else
            {
                _domainRoutes.Remove(srv.CanonKey);
                IniHelper.DeleteKey(_routesIni, "Routes", routeId);
                SetStatus($"Привязка доменов для «{srv.Name}» удалена.");
            }

            RefreshListView();
            await RestartActiveSlotsAsync();
        }

        private async void OpenAllDomainRoutesWindow()
        {
            var allServers = _profileCache.Values.SelectMany(e => e.Servers);
            using var dlg = new AllDomainRoutesForm(_domainRoutes, allServers, _routesIni, key =>
            {
                _domainRoutes.Remove(key);
                IniHelper.DeleteKey(_routesIni, "Routes", SystemUtils.CalcCrc32(key));
            });

            var res = dlg.ShowDialog(this);
            if (dlg.RoutesChanged)
            {
                RefreshListView();
                await RestartActiveSlotsAsync();
                SetStatus("Привязка доменов удалена.");
            }

            if (res == DialogResult.OK && dlg.ServerToEdit != null)
            {
                OpenDomainRouteWindow(dlg.ServerToEdit);
            }
        }

        private void LoadServerComments()
        {
            _serverComments.Clear();
            if (!File.Exists(_commentsIni) || new FileInfo(_commentsIni).Length <= 4) return;

            var hashMap = _profileCache.Values.SelectMany(e => e.Servers)
                .GroupBy(s => SystemUtils.CalcCrc32(s.CanonKey))
                .ToDictionary(g => g.Key, g => g.First().CanonKey);

            foreach (var kv in IniHelper.ReadSection(_commentsIni, "Comments"))
            {
                string canon = hashMap.TryGetValue(kv.Key, out var c) ? c : kv.Key;
                _serverComments[canon] = kv.Value.Replace(@"\n", "\n");
            }
        }

        private void OpenServerCommentWindow(ServerNode srv)
        {
            _serverComments.TryGetValue(srv.CanonKey, out string? cur);
            using var dlg = new ServerCommentForm(srv, cur);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            string keyId = SystemUtils.CalcCrc32(srv.CanonKey);
            if (!dlg.IsDeleted && !string.IsNullOrEmpty(dlg.CommentText))
            {
                _serverComments[srv.CanonKey] = dlg.CommentText;
                IniHelper.Write(_commentsIni, "Comments", keyId, dlg.CommentText.Replace("\n", @"\n"));
                SetStatus($"📝 Заметка сохранена для «{srv.Name}».");
            }
            else
            {
                _serverComments.Remove(srv.CanonKey);
                IniHelper.DeleteKey(_commentsIni, "Comments", keyId);
                SetStatus($"Заметка для «{srv.Name}» удалена.");
            }
            RefreshListView();
        }

        // ======================================================================
        // УПРАВЛЕНИЕ ПРОФИЛЯМИ И ПЕРЕНОС СЕРВЕРОВ МЕЖДУ ПРОФИЛЯМИ
        // ======================================================================
        private void ShowProfileMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("➕ Создать пустой профиль...", null, (_, _) => CreateNewProfile(false));
            menu.Items.Add($"📋 Дублировать текущий («{_currentProfile}»)...", null, (_, _) => CreateNewProfile(true));
            menu.Items.Add($"✏ Переименовать «{_currentProfile}»...", null, (_, _) => RenameCurrentProfile());
            if (_profileList.Count > 1)
                menu.Items.Add($"🗑 Удалить профиль «{_currentProfile}»", null, (_, _) => DeleteCurrentProfile());
            menu.Show(_btnProfMenu, new Point(0, _btnProfMenu.Height));
        }

        private void SwitchProfile(string targetProfile)
        {
            targetProfile = SanitizeProfileName(targetProfile);
            if (targetProfile == _currentProfile) return;

            if (_isAutoRotating) StopAutoRotate();

            if (_profileCache.TryGetValue(_currentProfile, out var curEntry))
            {
                curEntry.Servers = _servers;
                curEntry.TopIndex = _lv.TopItem?.Index ?? 0;
                curEntry.SelectedUids = GetSelectedServers().Select(s => s.Uid).ToHashSet();
            }

            SaveDatabase(_currentProfile);
            _currentProfile = targetProfile;
            IniHelper.Write(_configIni, "Profiles", "Current", _currentProfile);

            if (!_profileCache.ContainsKey(_currentProfile))
                _profileCache[_currentProfile] = new ProfileCacheEntry { Servers = LoadDatabaseFromFile(_currentProfile) };

            _servers = _profileCache[_currentProfile].Servers;
            _suppressProfileEvent = true;
            _cmbProfile.Items.Clear();
            _cmbProfile.Items.AddRange(_profileList.ToArray());
            _cmbProfile.SelectedItem = _currentProfile;
            _suppressProfileEvent = false;

            ApplyCurrentSort(false);
            RefreshListView();
            SetStatus($"Активный профиль: «{_currentProfile}» (серверов: {_servers.Count})");
        }

        private void CreateNewProfile(bool copyCurrent)
        {
            string prompt = copyCurrent ? "Введите имя для копии текущего профиля:" : "Введите имя нового пустого профиля:";
            string raw = ShowInputDialog("Новый профиль", prompt, "");
            if (string.IsNullOrWhiteSpace(raw)) return;

            string name = SanitizeProfileName(raw);
            if (_profileList.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show("Профиль с таким именем уже существует!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var list = new List<ServerNode>();
            if (copyCurrent)
            {
                foreach (var s in _servers)
                {
                    list.Add(new ServerNode
                    {
                        Uid = _nextUniqueId++,
                        Profile = name,
                        Id = list.Count + 1,
                        Uri = s.Uri,
                        CanonKey = s.CanonKey,
                        Name = s.Name,
                        Type = s.Type,
                        Addr = s.Addr,
                        Port = s.Port,
                        Net = s.Net,
                        Insecure = s.Insecure,
                        LocalPort = s.LocalPort,
                        Ping = s.Ping,
                        Speed = s.Speed,
                        PingHistory = s.PingHistory,
                        SpeedHistory = s.SpeedHistory,
                        ImageOk = s.ImageOk,
                        Fav = s.Fav
                    });
                }
            }
            _profileList.Add(name);
            SaveProfilesToIni();
            _profileCache[name] = new ProfileCacheEntry { Servers = list };
            SaveDatabaseToFile(name, list);
            SwitchProfile(name);
        }

        private void RenameCurrentProfile()
        {
            string raw = ShowInputDialog("Переименование профиля", $"Введите новое имя для профиля «{_currentProfile}»:", _currentProfile);
            if (string.IsNullOrWhiteSpace(raw)) return;

            string newName = SanitizeProfileName(raw);
            if (newName == _currentProfile) return;
            if (_profileList.Any(p => p.Equals(newName, StringComparison.OrdinalIgnoreCase) && !p.Equals(_currentProfile, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show("Профиль с таким именем уже существует!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SaveDatabase(_currentProfile);
            string oldName = _currentProfile;
            string oldDb = GetProfileDbPath(oldName);
            string newDb = GetProfileDbPath(newName);

            int idx = _profileList.IndexOf(oldName);
            if (idx >= 0) _profileList[idx] = newName;

            foreach (var s in _servers) s.Profile = newName;
            foreach (var slot in _runningSlots.Values.Where(x => x.Profile == oldName)) slot.Profile = newName;

            if (_profileCache.TryGetValue(oldName, out var entry))
            {
                _profileCache.Remove(oldName);
                _profileCache[newName] = entry;
            }

            string oldSub = IniHelper.Read(_configIni, "Subscriptions", oldName, "");
            if (!string.IsNullOrEmpty(oldSub))
            {
                IniHelper.DeleteKey(_configIni, "Subscriptions", oldName);
                IniHelper.Write(_configIni, "Subscriptions", newName, oldSub);
            }

            _currentProfile = newName;
            if (File.Exists(oldDb))
                try { File.Move(oldDb, newDb, true); } catch { }

            IniHelper.Write(_configIni, "Profiles", "Current", _currentProfile);
            SaveProfilesToIni();

            _suppressProfileEvent = true;
            _cmbProfile.Items.Clear();
            _cmbProfile.Items.AddRange(_profileList.ToArray());
            _cmbProfile.SelectedItem = _currentProfile;
            _suppressProfileEvent = false;

            UpdateStats();
            SetStatus($"Профиль переименован в «{_currentProfile}».");
        }

        private void DeleteCurrentProfile()
        {
            if (_profileList.Count <= 1) return;
            if (_runningSlots.Values.Any(x => x.Profile == _currentProfile))
            {
                MessageBox.Show("Сначала отключите активные серверы в этом профиле.", "Профиль активен", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show($"Удалить профиль «{_currentProfile}» и его файл базы серверов?", "Удаление профиля", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            string oldName = _currentProfile;
            string oldDb = GetProfileDbPath(oldName);
            _profileCache.Remove(oldName);
            _profileList.Remove(oldName);
            IniHelper.DeleteKey(_configIni, "Subscriptions", oldName);
            SaveProfilesToIni();
            SwitchProfile(_profileList[0]);
            try { if (File.Exists(oldDb)) File.Delete(oldDb); } catch { }
            SetStatus($"Профиль «{oldName}» удалён.");
        }

        private void OpenTransferToProfileWindow()
        {
            if (_profileList.Count <= 1) return;
            var selected = GetSelectedServers();
            if (selected.Count == 0) return;

            using var dlg = new ProfileTransferForm(_currentProfile, _profileList, selected.Count);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            string targetProf = dlg.TargetProfile;
            if (!_profileCache.ContainsKey(targetProf))
                _profileCache[targetProf] = new ProfileCacheEntry { Servers = LoadDatabaseFromFile(targetProf) };

            var targetList = _profileCache[targetProf].Servers;
            var targetKeys = new HashSet<string>(targetList.Select(x => x.CanonKey));

            int addedCnt = 0, skippedCnt = 0;
            var movedUids = new HashSet<int>();

            foreach (var s in selected)
            {
                bool isRunning = _runningSlots.TryGetValue(s.Uid, out var runSlot);

                if (dlg.SkipDuplicates && targetKeys.Contains(s.CanonKey))
                {
                    skippedCnt++;
                    if (dlg.IsMove)
                    {
                        if (isRunning) StopServerProxy(s, skipSave: true);
                        movedUids.Add(s.Uid);
                    }
                    continue;
                }

                targetKeys.Add(s.CanonKey);

                if (dlg.IsMove)
                {
                    s.Profile = targetProf;
                    s.Id = targetList.Count + 1;
                    targetList.Add(s);

                    if (isRunning && runSlot != null)
                        runSlot.Profile = targetProf;

                    movedUids.Add(s.Uid);
                }
                else
                {
                    targetList.Add(new ServerNode
                    {
                        Uid = _nextUniqueId++,
                        Profile = targetProf,
                        Id = targetList.Count + 1,
                        Uri = s.Uri,
                        CanonKey = s.CanonKey,
                        Name = s.Name,
                        Type = s.Type,
                        Addr = s.Addr,
                        Port = s.Port,
                        Net = s.Net,
                        Insecure = s.Insecure,
                        LocalPort = s.LocalPort,
                        Ping = s.Ping,
                        Speed = s.Speed,
                        PingHistory = s.PingHistory,
                        SpeedHistory = s.SpeedHistory,
                        ImageOk = s.ImageOk,
                        Fav = s.Fav
                    });
                }
                addedCnt++;
            }

            for (int i = 0; i < targetList.Count; i++) targetList[i].Id = i + 1;
            SaveDatabase(targetProf);

            if (dlg.IsMove && movedUids.Count > 0)
            {
                _servers = _servers.Where(x => !movedUids.Contains(x.Uid)).ToList();
                _profileCache[_currentProfile].Servers = _servers;
                RenumberServers();
                SaveDatabase(_currentProfile);
                RefreshListView();
            }

            string actionWord = dlg.IsMove ? "Перемещено" : "Скопировано";
            string dupNote = skippedCnt > 0 ? $" (дубликатов пропущено: {skippedCnt})" : "";
            SetStatus($"📦 {actionWord} в профиль «{targetProf}»: {addedCnt} шт.{dupNote}");
        }

        // ======================================================================
        // ЗАПУСК STREAMWATCHDOG, ГЕОМЕТРИЯ ОКНА И ХЕЛПЕРЫ VIRTUALMODE
        // ======================================================================
        private async void OpenImagePreviewWindow()
        {
            var selected = GetSelectedServers();

            // Если выделено 2 и более серверов — пакетная проверка через временные порты с сохранением в _Temp
            if (selected.Count > 1)
            {
                await RunBatchImageCheckToTempAsync(selected);
                return;
            }

            if (selected.Count == 1)
            {
                var srv = selected[0];
                bool isAlreadyRunning = _runningSlots.TryGetValue(srv.Uid, out var activeSlot);

                var dlg = isAlreadyRunning
                    ? new ImagePreviewForm(activeSlot!.LocalPort, $"#{srv.Id} {srv.Name}", _configIni)
                    : new ImagePreviewForm(0, $"#{srv.Id} {srv.Name}", _configIni,
                        async (url, ct) => await DownloadImageViaTempPortAsync(srv, url, ct));

                dlg.FormClosed += (_, _) =>
                {
                    if (dlg.LastDownloadSuccess.HasValue)
                    {
                        srv.ImageOk = dlg.LastDownloadSuccess.Value ? 1 : 0;
                        InvalidateServerRow(srv.Uid);
                        SaveDatabase(_currentProfile);
                        OnServerSelectionChanged();
                    }
                    dlg.Dispose();
                };
                dlg.Show(this);
                return;
            }

            if (_runningSlots.Count > 0)
            {
                var first = _runningSlots.Values.First();
                var dlg = new ImagePreviewForm(first.LocalPort, first.Server.Name, _configIni);
                dlg.FormClosed += (_, _) => dlg.Dispose();
                dlg.Show(this);
                return;
            }

            MessageBox.Show(this, "Выберите сервер(ы) в списке или включите любой прокси.", "Проверка картинкой", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task<byte[]> DownloadImageViaTempPortAsync(ServerNode srv, string imgUrl, CancellationToken ct)
        {
            var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts)
                ?? throw new InvalidOperationException("Не удалось разобрать ссылку сервера.");

            string engine = CoreConfigBuilder.ChooseEngineForServer(p, _xrayPath, _singBoxPath, forceTun: false);
            if (string.IsNullOrEmpty(engine))
                throw new InvalidOperationException("Не найдены ядра xray.exe или sing-box.exe.");

            int tempPort = 35080 + (srv.Uid % 2000);
            while (tempPort < 65000 && (!_reservedTestPorts.TryAdd(tempPort, 0) || SystemUtils.IsPortInUse(tempPort)))
            {
                _reservedTestPorts.TryRemove(tempPort, out _);
                tempPort++;
            }

            string wDir = Path.Combine(_workBaseDir, $"img1_{srv.Uid}_{tempPort}");
            try { if (Directory.Exists(wDir)) Directory.Delete(wDir, true); } catch { }
            Directory.CreateDirectory(wDir);

            Process? proc = null;
            try
            {
                string cfgJson = engine == "xray"
                    ? CoreConfigBuilder.BuildXrayConfigJson(p, tempPort, _xrayPath, false, _dnsRemoteUrl, null, isTest: true, opts: _transportOpts)
                    : CoreConfigBuilder.BuildSingBoxConfigJson(p, tempPort, _singBoxPath, _dnsRemoteUrl, false, false, null, isTest: true, opts: _transportOpts);

                if (string.IsNullOrEmpty(cfgJson))
                    throw new InvalidOperationException("Протокол не поддерживается ядром.");

                string cfgFile = Path.Combine(wDir, "config.json");
                await File.WriteAllTextAsync(cfgFile, cfgJson, new UTF8Encoding(false), ct);

                string coreExe = engine == "xray" ? _xrayPath : _singBoxPath;
                string logFile = Path.Combine(wDir, "core.log");
                proc = CoreProcessRunner.StartHiddenCore(coreExe, cfgFile, wDir, logFile);
                if (proc == null)
                    throw new InvalidOperationException("Не удалось запустить временный процесс ядра.");

                bool portReady = false;
                for (int i = 0; i < 20; i++)
                {
                    if (proc.HasExited)
                    {
                        string errTxt = File.Exists(logFile) ? await File.ReadAllTextAsync(logFile, Encoding.UTF8, ct) : "";
                        throw new InvalidOperationException($"Ядро ({engine}) упало: {errTxt.Trim()}");
                    }
                    if (ct.IsCancellationRequested)
                        throw new OperationCanceledException();
                    if (SystemUtils.IsPortInUse(tempPort))
                    {
                        portReady = true;
                        break;
                    }
                    await Task.Delay(150, ct);
                }
                if (!portReady)
                    throw new InvalidOperationException($"Ядро ({engine}) не открыло порт {tempPort} за 3 сек.");

                var (st, data) = await ImagePreviewForm.DownloadDualImageCheckAsync(
                    tempPort,
                    imgUrl,
                    "https://vk.com/images/icons/pwa/apple/default.png",
                    6000,
                    ct);
                if (st == 0 || data.Length == 0)
                    throw new InvalidOperationException("Не удалось скачать ни зарубежную, ни российскую картинку.");
                return data;
            }
            finally
            {
                CoreProcessRunner.StopProcessSafe(proc);
                _reservedTestPorts.TryRemove(tempPort, out _);
                try { Directory.Delete(wDir, true); } catch { }
            }
        }

        private async Task RunBatchImageCheckToTempAsync(List<ServerNode> targets)
        {
            if (_isTesting)
            {
                SetStatus("Дождитесь окончания текущего теста или нажмите Esc.");
                return;
            }

            string rawUrls = IniHelper.Read(_configIni, "ImageCheck", "Urls", "").Trim();
            string imgUrl = "";
            if (!string.IsNullOrEmpty(rawUrls) && !rawUrls.Contains("webpweb"))
            {
                string firstEntry = rawUrls.Split('|', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                int eq = firstEntry.IndexOf('=');
                imgUrl = (eq > 0 && !firstEntry[..eq].Contains(':')) ? firstEntry[(eq + 1)..].Trim() : firstEntry;
            }
            if (string.IsNullOrEmpty(imgUrl))
                imgUrl = "https://picsum.photos/800/500";

            string ruImgUrl = "https://vk.com/images/icons/pwa/apple/default.png";
            string tempOutDir = Path.Combine(_appDir, "_Temp");
            Directory.CreateDirectory(tempOutDir);

            // Очищаем старые картинки перед новой проверкой
            foreach (var oldFile in Directory.GetFiles(tempOutDir))
            {
                try { File.Delete(oldFile); } catch { }
            }

            _isTesting = true;
            _testCts = new CancellationTokenSource();
            var ct = _testCts.Token;

            int total = targets.Count;
            int done = 0;
            int savedForeign = 0;
            int savedRu = 0;
            var okServers = new ConcurrentBag<ServerNode>();

            SetStatus($"🖼 Двойная проверка картинкой (Мир + РФ, {total} шт.) в _Temp (Esc — стоп)...");

            using var sem = new SemaphoreSlim(Math.Max(1, _pingMaxWorkers));
            var tasks = targets.Select(async (srv, idx) =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (ct.IsCancellationRequested) return;
                    int imgStatus = await DownloadSingleServerImageToTempAsync(srv, imgUrl, ruImgUrl, tempOutDir, idx, ct);
                    int d = Interlocked.Increment(ref done);
                    if (imgStatus == 1)
                    {
                        Interlocked.Increment(ref savedForeign);
                        okServers.Add(srv);
                    }
                    else if (imgStatus == 2)
                    {
                        Interlocked.Increment(ref savedRu);
                    }

                    BeginInvoke(() =>
                    {
                        srv.ImageOk = imgStatus;
                        InvalidateServerRow(srv.Uid);
                        SetStatus($"🖼 Картинки в _Temp: {d} / {total} | 🌍 Мир: {savedForeign} | 🇷🇺 РФ: {savedRu} (Esc — стоп)");
                    });
                }
                finally
                {
                    sem.Release();
                }
            });

            try { await Task.WhenAll(tasks); } catch { }

            _isTesting = false;
            _testCts?.Dispose();
            _testCts = null;

            SaveDatabase(_currentProfile);

            // Копируем серверы, которые скачали картинку, в профиль "Основной"
            int transferredToMain = 0;
            string mainProfName = "Основной";
            if (!okServers.IsEmpty && !_currentProfile.Equals(mainProfName, StringComparison.OrdinalIgnoreCase))
            {
                if (!_profileList.Contains(mainProfName))
                {
                    _profileList.Insert(0, mainProfName);
                    SaveProfilesToIni();
                }
                if (!_profileCache.ContainsKey(mainProfName))
                    _profileCache[mainProfName] = new ProfileCacheEntry { Servers = LoadDatabaseFromFile(mainProfName) };

                var mainList = _profileCache[mainProfName].Servers;
                var mainKeys = new HashSet<string>(mainList.Select(x => x.CanonKey));

                foreach (var s in okServers.OrderBy(x => x.Id))
                {
                    if (!mainKeys.Add(s.CanonKey)) continue;
                    mainList.Add(new ServerNode
                    {
                        Uid = _nextUniqueId++,
                        Profile = mainProfName,
                        Id = mainList.Count + 1,
                        Uri = s.Uri,
                        CanonKey = s.CanonKey,
                        Name = s.Name,
                        Type = s.Type,
                        Addr = s.Addr,
                        Port = s.Port,
                        Net = s.Net,
                        Insecure = s.Insecure,
                        LocalPort = s.LocalPort,
                        Ping = s.Ping,
                        Speed = s.Speed,
                        PingHistory = s.PingHistory,
                        SpeedHistory = s.SpeedHistory,
                        ImageOk = 1,
                        Fav = s.Fav
                    });
                    transferredToMain++;
                }

                if (transferredToMain > 0)
                {
                    for (int i = 0; i < mainList.Count; i++) mainList[i].Id = i + 1;
                    SaveDatabase(mainProfName);
                }
            }

            int totalSaved = savedForeign + savedRu;
            string transferNote = transferredToMain > 0 ? $" | В «{mainProfName}» (Мир): {transferredToMain} шт." : "";
            SetStatus($"🖼 Проверка завершена: 🌍 Мир — {savedForeign}, 🇷🇺 РФ — {savedRu} из {total}{transferNote}.");
            if (totalSaved > 0)
            {
                try { Process.Start("explorer.exe", tempOutDir); } catch { }
            }
            else
            {
                MessageBox.Show(this, "Ни один из выбранных серверов не смог скачать картинку.", "Результат проверки", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task<int> DownloadSingleServerImageToTempAsync(
            ServerNode srv, string foreignUrl, string ruUrl, string outDir, int workerOffset, CancellationToken ct)
        {
            var p = ProxyUriParser.ParseFull(srv.Uri, _transportOpts);
            if (p == null) return 0;

            string engine = CoreConfigBuilder.ChooseEngineForServer(p, _xrayPath, _singBoxPath, forceTun: false);
            if (string.IsNullOrEmpty(engine)) return 0;

            int tempPort = 35080 + ((srv.Uid + workerOffset * 37) % 2000);
            while (tempPort < 65000 && (!_reservedTestPorts.TryAdd(tempPort, 0) || SystemUtils.IsPortInUse(tempPort)))
            {
                _reservedTestPorts.TryRemove(tempPort, out _);
                tempPort++;
            }

            string wDir = Path.Combine(_workBaseDir, $"img_{srv.Uid}_{tempPort}");
            try { if (Directory.Exists(wDir)) Directory.Delete(wDir, true); } catch { }
            Directory.CreateDirectory(wDir);

            Process? proc = null;
            try
            {
                string cfgJson = engine == "xray"
                    ? CoreConfigBuilder.BuildXrayConfigJson(p, tempPort, _xrayPath, false, _dnsRemoteUrl, null, isTest: true, opts: _transportOpts)
                    : CoreConfigBuilder.BuildSingBoxConfigJson(p, tempPort, _singBoxPath, _dnsRemoteUrl, false, false, null, isTest: true, opts: _transportOpts);

                if (string.IsNullOrEmpty(cfgJson)) return 0;

                string cfgFile = Path.Combine(wDir, "config.json");
                await File.WriteAllTextAsync(cfgFile, cfgJson, new UTF8Encoding(false), ct);

                string coreExe = engine == "xray" ? _xrayPath : _singBoxPath;
                proc = CoreProcessRunner.StartHiddenCore(coreExe, cfgFile, wDir, Path.Combine(wDir, "core.log"));
                if (proc == null) return 0;

                for (int i = 0; i < 15; i++)
                {
                    if (proc.HasExited || ct.IsCancellationRequested) return 0;
                    if (SystemUtils.IsPortInUse(tempPort)) break;
                    await Task.Delay(150, ct);
                }

                var (status, bytes) = await ImagePreviewForm.DownloadDualImageCheckAsync(tempPort, foreignUrl, ruUrl, 5000, ct);
                if (status == 0 || bytes.Length < 128) return 0;

                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);

                string ext = img.RawFormat.Equals(System.Drawing.Imaging.ImageFormat.Png) ? ".png" : ".jpg";
                string safeName = Regex.Replace(srv.Name, @"[\\/:*?""<>|]+", "_").Trim();
                if (safeName.Length > 60) safeName = safeName[..60];
                if (string.IsNullOrEmpty(safeName)) safeName = "Server";

                string prefix = status == 2 ? "RU_" : "";
                string fileName = $"{srv.Id:D3}_{prefix}{safeName}{ext}";
                await File.WriteAllBytesAsync(Path.Combine(outDir, fileName), bytes, ct);
                return status;
            }
            catch
            {
                return 0;
            }
            finally
            {
                CoreProcessRunner.StopProcessSafe(proc);
                _reservedTestPorts.TryRemove(tempPort, out _);
                try { Directory.Delete(wDir, true); } catch { }
            }
        }

        private void OpenStreamWatchdogWindow()
        {
            int targetPort = 3080;
            string srvName = "Локальный прокси";

            var selected = GetSelectedServers();
            if (selected.Count > 0)
            {
                targetPort = selected[0].LocalPort;
                srvName = selected[0].Name;
            }
            else if (_runningSlots.Count > 0)
            {
                var first = _runningSlots.Values.First();
                targetPort = first.LocalPort;
                srvName = first.Server.Name;
            }

            var wdForm = new StreamWatchdogForm(targetPort, srvName, _configIni, _speedTestUrl);
            wdForm.Show(this);
        }

        private void RestoreWindowAndColumns()
        {
            for (int i = 0; i < 9; i++)
            {
                int w = IniHelper.ReadInt(_configIni, "Columns", $"W{i + 1}", 0);
                if (w > 15) _lv.Columns[i].Width = w;
            }
            int x = IniHelper.ReadInt(_configIni, "Window", "X", -1);
            int y = IniHelper.ReadInt(_configIni, "Window", "Y", -1);
            int winW = IniHelper.ReadInt(_configIni, "Window", "W", 1060);
            int winH = IniHelper.ReadInt(_configIni, "Window", "H", 540);

            if (winW >= 300 && winH >= 200) Size = new Size(winW, winH);
            if (x >= 0 && y >= 0) { StartPosition = FormStartPosition.Manual; Location = new Point(x, y); }
        }

        private void SaveWindowAndColumns()
        {
            try
            {
                if (WindowState == FormWindowState.Normal)
                {
                    IniHelper.Write(_configIni, "Window", "X", Location.X.ToString());
                    IniHelper.Write(_configIni, "Window", "Y", Location.Y.ToString());
                    IniHelper.Write(_configIni, "Window", "W", Size.Width.ToString());
                    IniHelper.Write(_configIni, "Window", "H", Size.Height.ToString());
                }
                for (int i = 0; i < 9; i++)
                    IniHelper.Write(_configIni, "Columns", $"W{i + 1}", _lv.Columns[i].Width.ToString());
            }
            catch { }
        }

        private List<ServerNode> GetSelectedServers()
        {
            var res = new List<ServerNode>(_lv.SelectedIndices.Count);
            foreach (int idx in _lv.SelectedIndices.Cast<int>().OrderBy(x => x))
            {
                if (idx >= 0 && idx < _visibleServers.Count)
                    res.Add(_visibleServers[idx]);
            }
            return res;
        }

        private ServerNode? FindServerById(int id) => _servers.FirstOrDefault(s => s.Id == id);

        private int FindVisibleRowByUid(int uid)
        {
            for (int i = 0; i < _visibleServers.Count; i++)
                if (_visibleServers[i].Uid == uid) return i;
            return -1;
        }

        private void InvalidateServerRow(int uid)
        {
            if (InvokeRequired) { BeginInvoke(() => InvalidateServerRow(uid)); return; }
            int idx = FindVisibleRowByUid(uid);
            if (idx >= 0 && idx < _lv.VirtualListSize)
                _lv.RedrawItems(idx, idx, invalidateOnly: true);
        }

        private void SetStatus(string msg)
        {
            if (InvokeRequired) { BeginInvoke(() => SetStatus(msg)); return; }
            _lblStatus.Text = msg;
        }

        private static string ShowInputDialog(string title, string prompt, string defaultVal)
        {
            using var form = new Form { Text = title, Size = new Size(360, 155), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
            var lbl = new Label { Text = prompt, Location = new Point(12, 12), Size = new Size(320, 22) };
            var tb = new TextBox { Text = defaultVal, Location = new Point(12, 40), Size = new Size(320, 24) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(172, 76), Size = new Size(75, 26) };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Location = new Point(257, 76), Size = new Size(75, 26) };
            form.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog() == DialogResult.OK ? tb.Text : "";
        }

        private sealed class BufferedListView : ListView
        {
            public BufferedListView()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
                UpdateStyles();
            }
        }
    }
}
