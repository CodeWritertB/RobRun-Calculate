using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Farm layouts, table upgrades, revenue estimates, and tax controls.
partial class RobRunDesk : Form
{
    static readonly int[] PackagePrices = {4000,6000,8000};
    readonly int[,,] plants = new int[2,6,6];
    readonly int[,] modules = new int[2,6];
    readonly bool[] farmBonus = {true,true};

    readonly int[] brush = {1,1};
    readonly decimal[] businessRates = new decimal[5];
    readonly string[] businessNames = new string[5];
    readonly ToolTip dashboardTips = new ToolTip();

    static decimal[] HarvestRevenue(int[] bushes, bool bonus)
    {
        int value = bushes.Select((count, i) => count * PackagePrices[i]).Sum();
        return new[] {2m * value, (bonus ? 6m : 4m) * value, (bonus ? 3.75m : 3m) * value};
    }
    readonly decimal[,] farmTotals = new decimal[2,4];
    MotionLabel combined;
    void UpdateCombined()
    {
        if (combined == null) return;
        combined.Text = string.Format("Диапазон {0:N0}–{1:N0} $    ·    Среднее {2:N0} $ за сбор    ·    {3:N0} $/ч",
            farmTotals[0,0]+farmTotals[1,0],farmTotals[0,1]+farmTotals[1,1],
            farmTotals[0,2]+farmTotals[1,2],farmTotals[0,3]+farmTotals[1,3]);
    }


    void BuildTimers(TabControl tabs)
    {
        var page = new TabPage("Фермы и налоги") { BackColor = Ink };
        tabs.TabPages.Add(page);
        var content = new Panel { BackColor = Ink };
        page.Controls.Add(content);
        content.Controls.Add(DashLabel("Урожай и сбор налогов", 0, 0, 460, 28, 12, Muted));
        var sound = BoardButton("Звук уведомлений",Slate,957,0,225,32);
        sound.Click += (s,e) => ChooseSound();
        content.Controls.Add(sound);
        for (int farm = 0; farm < 2; farm++)
        {
            var card = new GlassPanel { Bounds = new Rectangle(452 * farm, 40, 440, 626) };
            content.Controls.Add(card);
            BuildFarmCard(card, farm);
        }
        var tax = new GlassPanel { Bounds = new Rectangle(904,40,282,626) };
        content.Controls.Add(tax);
        BuildTaxCard(tax);

        var totals = new GlassPanel { Bounds = new Rectangle(0,680,1186,70) };
        totals.Controls.Add(DashLabel("Обе фермы · один сбор с каждой",14,5,700,25,11,Muted));
        combined = new MotionLabel { Bounds = new Rectangle(14,32,1158,30), ForeColor = Gold,
            BackColor = Color.Transparent, Font = new Font(Font.FontFamily,12,FontStyle.Bold) };
        totals.Controls.Add(combined);
        content.Controls.Add(totals);
        UpdateCombined();
        FitPage(page,content,new Size(1186,750),1.65);
    }
    void BuildFarmCard(Panel card, int farm)
    {
        int id = farm + 1;
        card.Controls.Add(DashLabel(names[id], 13,8,252,31,16,Violet));
        var palette = new Button[4];
        string[] labels = {"Пусто","Зел.","Фиол.","Зол."};
        string[] fullNames = {"Пустой слот","Зелёный куст","Фиолетовый куст","Золотой куст"};
        Color[] colors = {Slate,Color.FromArgb(37,111,79),Color.FromArgb(103,66,156),Color.FromArgb(123,91,36)};
        var summary = new MotionLabel { Bounds = new Rectangle(13,450,400,72), Font = Font, ForeColor = Gold, BackColor = Color.Transparent };
        var slots = new Button[6,6];
        var times = new Button[6];
        var styles = new List<Action>();
        Func<int,int> seconds = table => {
            int mask = modules[farm,table];
            return Grow(((mask & 1) != 0 ? 12 : 0) + ((mask & 2) != 0 ? 14 : 0) + ((mask & 4) != 0 ? 24 : 0), true);
        };
        Func<int,bool> occupied = table => Enumerable.Range(0,6).Any(slot => plants[farm,table,slot] != 0);
        Func<decimal> duration = () => Enumerable.Range(0,6).Where(occupied).Select(table => seconds(table)/60m)
            .DefaultIfEmpty(minutes[id]).Max();
        Action refresh = () => {
            int[] counts = new int[3];
            for (int i = 0; i < palette.Length; i++)
                palette[i].FlatAppearance.BorderColor = brush[farm] == i ? Gold : Slate;
            decimal hourly = 0;
            for (int table = 0; table < 6; table++)
            {
                int[] tableCounts = new int[3];
                if (benchDue[farm,table] == 0) times[table].Text = TimeSpan.FromSeconds(seconds(table)).ToString(seconds(table)>=3600 ? @"h\:mm\:ss" : @"mm\:ss");
                for (int slot = 0; slot < 6; slot++)
                {
                    int plant = plants[farm,table,slot];
                    slots[table,slot].BackColor = colors[plant];
                    var tile = (FluentButton)slots[table,slot];
                    tile.Glyph = plant == 0 ? 0 : 1;
                    tile.Accent = new[] {Muted,Mint,Violet,Gold}[plant];
                    tile.Text = plant == 0 ? "+" : "";
                    tile.Invalidate();
                    dashboardTips.SetToolTip(slots[table,slot], fullNames[plant]);
                    if (plant != 0) { counts[plant-1]++; tableCounts[plant-1]++; }
                }
                hourly += HarvestRevenue(tableCounts,farmBonus[farm])[2]*3600/seconds(table);
            }
            var revenue = HarvestRevenue(counts,farmBonus[farm]);
            for (int i = 0; i < revenue.Length; i++) farmTotals[farm,i]=revenue[i];
            farmTotals[farm,3]=hourly;
            UpdateCombined();
            summary.Text = string.Format("{0}/36 кустов   ·   {1:N0}–{2:N0} $ за сбор\nВ среднем {3:N0} $ за сбор   ·   {4:N0} $/ч",counts.Sum(),revenue[0],revenue[1],revenue[2],hourly);
        };
        for (int i = 0; i < 4; i++)
        {
            int choice = i;
            palette[i] = BoardButton(labels[i],colors[i],13+i*64,46,61,28);
            palette[i].Click += (s,e) => { brush[farm]=choice; refresh(); };
            card.Controls.Add(palette[i]);
        }
        card.Controls.Add(DashLabel("Выбери цвет и нажми ячейку",13,77,253,23,9,Muted));
        for (int table = 0; table < 6; table++)
        {
            int t = table;
            int x = 12 + table % 3 * 140;
            int y = 108 + table / 3 * 143;
            var bench = new GlassPanel { Bounds = new Rectangle(x,y,134,131) };
            card.Controls.Add(bench);
            bench.Controls.Add(DashLabel("Стол " + (table+1),8,5,62,23,10,Color.Gainsboro));
            times[table] = BoardButton("",Slate,68,4,62,24);
            times[table].Font = new Font(Font.FontFamily,8);
            benchClock[farm,table] = times[table];
            dashboardTips.SetToolTip(times[table],"Запустить или перезапустить таймер этого стола");
            times[table].Click += (s,e) => {
                if (benchDue[farm,t] > DateTime.UtcNow.Ticks && MessageBox.Show(this,"Перезапустить таймер стола?","Ферма",MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
                benchDue[farm,t]=DateTime.UtcNow.AddSeconds(seconds(t)).Ticks;
                Save(); RefreshTimers();
            };
            bench.Controls.Add(times[table]);
            string[] upgrades = {"Вентилятор +12%","Насос +14%","УФ-лампа +24%"};
            for (int module = 0; module < 3; module++)
            {
                int bit = 1 << module;
                var toggle = BoardButton(new[] {"I","II","III"}[module],(modules[farm,t] & bit) != 0 ? colors[2] : Slate,8+module*40,96,36,26);
                var icon = (FluentButton)toggle;
                icon.Glyph = module + 2;
                icon.Text = "";
                icon.AccessibleName = upgrades[module];
                Color tier = new[] {Mint,Violet,Gold}[module];
                Action style = () => {
                    bool installed = (modules[farm,t] & bit) != 0;
                    icon.Accent = installed ? tier : Color.FromArgb(126,130,148);
                    icon.FlatAppearance.BorderColor = installed ? tier : Slate;
                    icon.BackColor = installed ? colors[(int)Math.Log(bit,2)+1] : Slate;
                    icon.Invalidate();
                };
                styles.Add(style);
                style();
                dashboardTips.SetToolTip(toggle,upgrades[module]);
                toggle.Click += (s,e) => {
                    modules[farm,t] ^= bit;
                    style();
                    refresh(); Save();
                };
                bench.Controls.Add(toggle);
            }
            for (int slot = 0; slot < 6; slot++)
            {
                int index = slot;
                var cell = BoardButton("",Slate,8+(slot%3)*40,31+(slot/3)*31,36,27);
                cell.Click += (s,e) => {
                    plants[farm,t,index] = plants[farm,t,index] == brush[farm] ? 0 : brush[farm];
                    refresh(); Save();
                };
                slots[table,slot] = cell;
                bench.Controls.Add(cell);
            }
        }
        var wipe=BoardButton("Очистить ферму",Slate,274,46,153,28);
        wipe.Click+=(s,e)=>{
            if(MessageBox.Show(this,"Удалить кусты, улучшения и таймеры этой фермы?","Очистка фермы",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            for(int t=0;t<6;t++){modules[farm,t]=0;benchDue[farm,t]=0;for(int slot=0;slot<6;slot++)plants[farm,t,slot]=0;}
            deadlines[id]=0;notified[id]=false;
            foreach(var style in styles)style();
            refresh(); Save(); RefreshTimers();
        };
        card.Controls.Add(wipe);
        var bonus = (FluentButton)BoardButton("Район III · бонус сбора 50%",Slate,13,403,260,26);
        bonus.IsSwitch = true;
        bonus.SwitchedOn = farmBonus[farm];
        bonus.AccessibleRole = AccessibleRole.CheckButton;
        card.Controls.Add(DashLabel("Все три улучшения · 30 мин",13,427,255,24,9,Muted));
        bonus.Click += (s,e) => {
            farmBonus[farm] = !farmBonus[farm];
            bonus.SwitchedOn = farmBonus[farm];
            bonus.Invalidate(); refresh(); Save();
        };
        card.Controls.Add(bonus);
        card.Controls.Add(summary);
        card.Controls.Add(DashLabel("Таймер по самому медленному столу",13,522,255,23,9,Muted));
        AddCountdown(card,id,548,duration);
        var remaining = BoardButton("По проценту роста",Slate,218,585,187,30);
        remaining.Click += (s,e) => StartFromProgress(id,duration,Enumerable.Range(1,6).Select(n => "Стол " + n).ToArray(),n => seconds(n)/60m);
        card.Controls.Add(remaining);
        refresh();
    }

    void BuildTaxCard(Panel card)
    {
        card.Controls.Add(DashLabel("Налоги",13,8,255,31,16,Gold));
        card.Controls.Add(DashLabel("С локации · 60 мин",13,50,255,27,12,Color.Gainsboro));
        AddCountdown(card,0,81,() => 60);
        card.Controls.Add(DashLabel("С бизнеса · 180 мин",13,172,255,27,12,Color.Gainsboro));
        AddCountdown(card,4,202,() => 180);
        card.Controls.Add(DashLabel("Бизнес / территория",13,284,145,24,9,Muted));
        card.Controls.Add(DashLabel("Ставка $/час",163,284,105,24,9,Muted));
        var total = DashLabel("",13,483,255,58,12,Gold);
        card.Controls.Add(DashLabel("Оценка выплаты",13,470,250,20,9,Muted));
        Action refresh = () => total.Text = string.Format("{0:N0} $ за 3 часа\n{1:N0} $ за сутки", businessRates.Sum()*3,businessRates.Sum()*24);
        for (int i = 0; i < 5; i++)
        {
            int slot = i;
            int y = 314 + i * 32;
            var name = (FluentButton)BoardButton(string.IsNullOrWhiteSpace(businessNames[i]) ? "Выбрать бизнес" : businessNames[i],Slate,13,y,142,26);
            name.ShowChevron = true;
            string[] options = {
                "Аптека", "Аптека 2", "Ocean Breeze Café", "Rusty Burgers Café",
                "Магазин продуктов 1", "Магазин продуктов 2", "Магазин продуктов 3",
                "Оружейный · Восток", "Оружейный · Запад", "Снаряжение · Восток", "Снаряжение · Запад",
                "Отель Seasons", "Отель Reef", "Электроника 1", "Электроника 2",
                "Заправка", "Стрип-клуб", "Ювелирный · Восток", "Ювелирный · Запад",
                "Банк Looty Bay", "Галерея", "Гранд-отель" };
            var rate = new TextBox { Bounds = new Rectangle(162,y,105,26), BackColor = Slate,
                ForeColor = Color.White, BorderStyle = BorderStyle.None, MaxLength = 10,
                Text = businessRates[i].ToString() };
            var menu = new DarkMenu();
            var empty = menu.Items.Add("Очистить слот");
            empty.ForeColor = Color.White;
            empty.Click += (s,e) => { businessNames[slot] = ""; name.Text = "Выбрать бизнес"; rate.Text = "0"; Save(); };
            for (int j = 0; j < options.Length; j++)
            {
                int index = j;
                var entry = menu.Items.Add(options[j]);
                entry.ForeColor = Color.White;
                entry.Click += (s,e) => {
                    businessNames[slot] = options[index];
                    name.Text = options[index];
                    rate.Text = (index < 15 ? 83333 : index < 19 ? 166667 : 300000).ToString();
                    Save();
                };
            }
            var custom = menu.Items.Add("Свой объект…");
            custom.ForeColor = Color.White;
            custom.Click += (s,e) => {
                using (var prompt = new Form { Text = "Название объекта", StartPosition = FormStartPosition.CenterParent,
                    BackColor = Ink, ClientSize = new Size(330,95), FormBorderStyle = FormBorderStyle.FixedDialog,
                    MinimizeBox = false, MaximizeBox = false })
                {
                    var input = new TextBox { Bounds = new Rectangle(12,13,306,25), BackColor = Slate, ForeColor = Color.White,
                        MaxLength = 70, Text = businessNames[slot] ?? "" };
                    var accept = BoardButton("Сохранить",Slate,12,48,105,30);
                    accept.DialogResult = DialogResult.OK;
                    prompt.Controls.Add(input); prompt.Controls.Add(accept); prompt.AcceptButton = accept;
                    if (prompt.ShowDialog(this) != DialogResult.OK) return;
                    businessNames[slot] = input.Text.Trim();
                    name.Text = businessNames[slot].Length > 0 ? businessNames[slot] : "Выбрать бизнес";
                    Save();
                }
            };
            name.ContextMenuStrip = menu;
            name.Disposed += (s,e) => menu.Dispose();
            name.Click += (s,e) => menu.Show(name,new Point(0,name.Height));
            rate.TextChanged += (s,e) => {
                decimal value;
                bool valid = decimal.TryParse(rate.Text,out value) && value >= 0 && value <= 1000000000;
                rate.ForeColor = valid || rate.Text.Length == 0 ? Color.White : Gold;
                businessRates[slot] = valid ? value : 0;
                refresh(); Save();
            };
            card.Controls.Add(name);
            card.Controls.Add(rate);
        }
        card.Controls.Add(total);
        card.Controls.Add(DashLabel("Ставки из списка — оценки по тиру.\nУточни фактическую ставку в игре.",13,550,254,51,9,Muted));
        refresh();
    }
}
