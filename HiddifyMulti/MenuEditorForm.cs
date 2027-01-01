using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HiddifyMulti
{
    public class MenuItemConfig
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public bool Visible { get; set; } = true;
    }

    public static class MenuLayoutManager
    {
        public static List<MenuItemConfig> GetDefaultContextMenu() => new()
        {
            new() { Id = "toggle_proxy",   Title = "▶ Запустить / Остановить прокси" },
            new() { Id = "toggle_fav",     Title = "⭐ Добавить / Убрать из избранного" },
            new() { Id = "clear_fav_sel",  Title = "☆ Убрать избранное у всех выделенных" },
            new() { Id = "transfer_prof",  Title = "📦 Перенести выбранные в профиль..." },
            new() { Id = "comment",        Title = "💬 Добавить / Изменить заметку..." },
            new() { Id = "change_port",    Title = "🔧 Изменить локальный порт..." },
            new() { Id = "domain_route",   Title = "🎯 Назначить сайты на этот сервер..." },
            new() { Id = "move_pos",       Title = "🔢 Задать порядковый номер (№)..." },
            new() { Id = "edit_fields",    Title = "📝 Редактировать параметры сервера (по полям)..." },
            new() { Id = "link_tuner",     Title = "🛠 Быстрый / Массовый тюнинг ссылок..." },
            new() { Id = "img_check",      Title = "🖼 Проверить картинкой из сети (без кэша)..." },
            new() { Id = "watchdog",       Title = "📈 Тест стабильности потока (5 мин)..." },
            new() { Id = "test_ping",      Title = "⚡ Тест задержки (выбранных)" },
            new() { Id = "retry_insecure", Title = "🔓 Дожать таймауты с allowInsecure=1" },
            new() { Id = "test_speed",     Title = "🚀 Тест скорости скачивания (выбранных)" },
            new() { Id = "clear_metrics",  Title = "🧹 Очистить результаты пинга и скорости" },
            new() { Id = "export_sub",     Title = "📤 Экспортировать конфигурацию" },
            new() { Id = "remove_dups",    Title = "🧬 Удалить дубликаты во всей базе" },
            new() { Id = "del_timeouts",   Title = "🧹 Удалить из выбранных с таймаутом" },
            new() { Id = "del_selected",   Title = "🗑 Удалить выбранные [Del]" }
        };

        public static List<MenuItemConfig> GetDefaultActionsMenu() => new()
        {
            new() { Id = "bg_monitor",     Title = "🩺 Фоновый мониторинг (живой пульс)..." },
            new() { Id = "auto_failover",  Title = "🛡 Автопереключение на резервный ⭐ при обрыве" },
            new() { Id = "bypass_ru",      Title = "🇷🇺 Обход РФ (напрямую без VPN)" },
            new() { Id = "watchdog",       Title = "📈 Тест стабильности потока (5 мин)..." },
            new() { Id = "ping_all",       Title = "⚡ Проверить пинг всех видимых" },
            new() { Id = "speed_all",      Title = "🚀 Тест скорости всех видимых" },
            new() { Id = "filter_img",     Title = "🖼 Показать только с картинкой (фильтр)" },
            new() { Id = "top_img",        Title = "🖼 Поднять серверы с картинкой наверх списка" },
            new() { Id = "select_img",     Title = "🖼 Выделить все, где прошла картинка" },
            new() { Id = "filter_fav",     Title = "⭐ Показать только избранные (фильтр)" },
            new() { Id = "top_fav",        Title = "⭐ Поднять избранные наверх списка" },
            new() { Id = "sort_alpha",     Title = "🔤 Сортировать по алфавиту (А → Я)" },
            new() { Id = "sort_ping",      Title = "⏱ Сортировать по задержке (пинг)" },
            new() { Id = "sort_speed",     Title = "⚡ Сортировать по скорости (быстрые сверху)" },
            new() { Id = "sort_id",        Title = "🔢 Сортировать по порядку (№)" },
            new() { Id = "remove_dups",    Title = "🧬 Удалить дубликаты в базе" },
            new() { Id = "reset_ports",    Title = "🔄 Сбросить лок. порты всех строк на 3080" },
            new() { Id = "stop_all",       Title = "🛑 Остановить все активные прокси" },
            new() { Id = "all_routes",     Title = "🎯 Привязанные домены (routes.ini)..." },
            new() { Id = "update_geo",     Title = "🌍 Скачать / обновить базы GeoIP и GeoSite" },
            new() { Id = "open_db",        Title = "📂 Открыть файл базы текущего профиля" },
            new() { Id = "open_ini",       Title = "⚙ Открыть настройки (multi_config.ini)" }
        };

        public static List<MenuItemConfig> LoadLayout(string iniPath, string keyName, List<MenuItemConfig> defaults)
        {
            string raw = IniHelper.Read(iniPath, "MenuLayout", keyName, "").Trim();
            if (string.IsNullOrEmpty(raw))
                return defaults.Select(x => new MenuItemConfig { Id = x.Id, Title = x.Title, Visible = x.Visible }).ToList();

            var defMap = defaults.ToDictionary(x => x.Id, x => x.Title);
            var result = new List<MenuItemConfig>();
            var seen = new HashSet<string>();

            foreach (var token in raw.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = token.Split(':');
                string id = parts[0].Trim();
                if (!defMap.TryGetValue(id, out var title) || !seen.Add(id)) continue;
                bool vis = parts.Length < 2 || parts[1].Trim() == "1";
                result.Add(new MenuItemConfig { Id = id, Title = title, Visible = vis });
            }

            foreach (var d in defaults)
            {
                if (seen.Add(d.Id))
                    result.Add(new MenuItemConfig { Id = d.Id, Title = d.Title, Visible = true });
            }
            return result;
        }

        public static void SaveLayout(string iniPath, string keyName, List<MenuItemConfig> items)
        {
            string serialized = string.Join("|", items.Select(x => $"{x.Id}:{(x.Visible ? 1 : 0)}"));
            IniHelper.Write(iniPath, "MenuLayout", keyName, serialized);
        }
    }

    public class MenuEditorForm : Form
    {
        private readonly string _iniPath;
        private List<MenuItemConfig> _ctxItems;
        private List<MenuItemConfig> _actItems;

        private TabControl _tabs = null!;
        private CheckedListBox _clbCtx = null!;
        private CheckedListBox _clbAct = null!;

        public MenuEditorForm(string iniPath)
        {
            _iniPath = iniPath;
            _ctxItems = MenuLayoutManager.LoadLayout(_iniPath, "ContextMenu", MenuLayoutManager.GetDefaultContextMenu());
            _actItems = MenuLayoutManager.LoadLayout(_iniPath, "ActionsMenu", MenuLayoutManager.GetDefaultActionsMenu());

            Text = "🎛 Настройка порядка и видимости меню";
            Size = new Size(510, 485);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9f);

            InitializeComponents();
            PopulateList(_clbCtx, _ctxItems);
            PopulateList(_clbAct, _actItems);
        }

        private void InitializeComponents()
        {
            var lblHint = new Label
            {
                Text = "Отметьте галочками нужные пункты и расставьте их в удобном порядке:",
                Location = new Point(12, 10),
                Size = new Size(470, 20)
            };

            _tabs = new TabControl { Location = new Point(12, 34), Size = new Size(375, 360) };
            var tabCtx = new TabPage("Контекстное меню (ПКМ)");
            var tabAct = new TabPage("Меню действий (⚙)");

            _clbCtx = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None };
            _clbAct = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None };

            tabCtx.Controls.Add(_clbCtx);
            tabAct.Controls.Add(_clbAct);
            _tabs.TabPages.Add(tabCtx);
            _tabs.TabPages.Add(tabAct);

            var btnUp = new Button { Text = "▲ Вверх", Location = new Point(395, 58), Size = new Size(88, 30) };
            var btnDown = new Button { Text = "▼ Вниз", Location = new Point(395, 94), Size = new Size(88, 30) };
            var btnAll = new Button { Text = "☑ Все", Location = new Point(395, 145), Size = new Size(88, 28) };
            var btnReset = new Button { Text = "↩ Сброс", Location = new Point(395, 180), Size = new Size(88, 28) };

            btnUp.Click += (_, _) => MoveSelected(-1);
            btnDown.Click += (_, _) => MoveSelected(1);
            btnAll.Click += (_, _) =>
            {
                var clb = GetActiveBox();
                for (int i = 0; i < clb.Items.Count; i++) clb.SetItemChecked(i, true);
            };
            btnReset.Click += (_, _) =>
            {
                if (_tabs.SelectedIndex == 0)
                {
                    _ctxItems = MenuLayoutManager.GetDefaultContextMenu();
                    PopulateList(_clbCtx, _ctxItems);
                }
                else
                {
                    _actItems = MenuLayoutManager.GetDefaultActionsMenu();
                    PopulateList(_clbAct, _actItems);
                }
            };

            var btnSave = new Button
            {
                Text = "💾 Сохранить",
                Location = new Point(12, 405),
                Size = new Size(230, 32),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            var btnCancel = new Button { Text = "Отмена", Location = new Point(252, 405), Size = new Size(231, 32) };

            btnSave.Click += (_, _) =>
            {
                SyncFromBox(_clbCtx, _ctxItems);
                SyncFromBox(_clbAct, _actItems);
                MenuLayoutManager.SaveLayout(_iniPath, "ContextMenu", _ctxItems);
                MenuLayoutManager.SaveLayout(_iniPath, "ActionsMenu", _actItems);
                DialogResult = DialogResult.OK;
                Close();
            };

            btnCancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            Controls.AddRange(new Control[] { lblHint, _tabs, btnUp, btnDown, btnAll, btnReset, btnSave, btnCancel });
        }

        private CheckedListBox GetActiveBox() => _tabs.SelectedIndex == 0 ? _clbCtx : _clbAct;
        private List<MenuItemConfig> GetActiveList() => _tabs.SelectedIndex == 0 ? _ctxItems : _actItems;

        private static void PopulateList(CheckedListBox clb, List<MenuItemConfig> items)
        {
            clb.Items.Clear();
            foreach (var it in items)
                clb.Items.Add(it.Title, it.Visible);
        }

        private static void SyncFromBox(CheckedListBox clb, List<MenuItemConfig> items)
        {
            for (int i = 0; i < items.Count && i < clb.Items.Count; i++)
                items[i].Visible = clb.GetItemChecked(i);
        }

        private void MoveSelected(int delta)
        {
            var clb = GetActiveBox();
            var list = GetActiveList();
            int idx = clb.SelectedIndex;
            if (idx < 0) return;

            int newIdx = idx + delta;
            if (newIdx < 0 || newIdx >= list.Count) return;

            SyncFromBox(clb, list);
            var item = list[idx];
            list.RemoveAt(idx);
            list.Insert(newIdx, item);

            PopulateList(clb, list);
            clb.SelectedIndex = newIdx;
        }
    }
}
