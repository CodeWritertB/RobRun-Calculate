using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Renders the roulette table and recent outcomes for the selected mode.
partial class RobRunDesk : Form
{
    readonly Dictionary<Button, int[]> bets = new Dictionary<Button, int[]>();
    readonly Button[] pockets = new Button[37];
    readonly ToolTip rouletteTips = new ToolTip();
    FlowLayoutPanel history;
    Label analysis;
    Label pick;
    Label pickDetail;
    Label verification;
    Button selectedBet;
    bool dozenMode;
    bool standardMode;
    string ModeName { get { return standardMode ? "standard" : dozenMode ? "dozen" : "series"; } }
    void BuildRoulette(TabControl tabs)
    {
        var page = new TabPage("Рулетка") { BackColor = Color.FromArgb(21, 28, 38) };
        tabs.TabPages.Add(page);
        var board = new Panel { Location = new Point(16, 10), Size = new Size(800, 615) };
        page.Controls.Add(board);
        var ivory = Color.FromArgb(245, 239, 218);
        var slate = Color.FromArgb(50, 67, 82);
        var teal = Color.FromArgb(26, 105, 96);
        var red = Color.FromArgb(162, 46, 61);
        var black = Color.FromArgb(44, 49, 61);
        var title = BoardLabel("Стол рулетки", 0, 0, 200, 31);
        title.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
        board.Controls.Add(title);
        var plan = BoardButton("Режимы ставок",slate,337,0,145,31);
        plan.Text = "Расклад и лимиты";
        plan.Click += (s,e) => { BettingPlan(); Save(); RefreshSpins(); };
        board.Controls.Add(plan);
        var ledger=BoardButton("Банк и системы",Slate,204,0,127,31);
        var ledgerPanel=new Panel { BackColor=Ink, ForeColor=Color.White, Font=Font, Visible=false };
        page.Controls.Add(ledgerPanel);


        ledger.Click+=(s,e)=>{board.Hide();ledgerPanel.Show();ledgerPanel.BringToFront();};
        board.Controls.Add(ledger);
        var clear = BoardButton("Очистить стол", slate, 494, 0, 145, 31);
        clear.Click += (s,e) => {
            if (spins.Count == 0 || MessageBox.Show(this,"Очистить спины и проверки текущего стола?", "Новый стол",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            spins.Clear();
            forecastChecks.Clear();
            Save();
            RefreshSpins();
        };
        board.Controls.Add(clear);
        var undo = BoardButton("Отменить ввод", slate, 651, 0, 145, 31);
        undo.Click += (s,e) => { if (spins.Count > 0) { spins.RemoveAt(spins.Count - 1); forecastChecks.RemoveAt(forecastChecks.Count - 1); Save(); RefreshSpins(); } };
        board.Controls.Add(undo);
        board.Controls.Add(BoardLabel("Нажми выпавшее число, чтобы записать спин.",0,34,400,23));
        var standard = BoardButton("Стандартный",Slate,419,34,123,27);
        var seriesMode = BoardButton("Серия 1–3–7…",Slate,545,34,123,27);
        var dozensMode = BoardButton("Мои дюжины",Slate,673,34,123,27);
        Action markMode = () => {
            standard.FlatAppearance.BorderColor = standardMode ? Violet : Slate;
            seriesMode.FlatAppearance.BorderColor = !standardMode && !dozenMode ? Violet : Slate;
            dozensMode.FlatAppearance.BorderColor = dozenMode ? Violet : Slate;
            standard.Invalidate(); seriesMode.Invalidate(); dozensMode.Invalidate();
        };
        standard.Click += (s,e) => { standardMode=true; dozenMode=false; markMode(); Save(); RefreshSpins(); };
        seriesMode.Click += (s,e) => { standardMode=false; dozenMode=false; markMode(); Save(); RefreshSpins(); };
        dozensMode.Click += (s,e) => { standardMode=false; dozenMode=true; markMode(); Save(); RefreshSpins(); };
        board.Controls.Add(standard); board.Controls.Add(seriesMode); board.Controls.Add(dozensMode);
        markMode();

        for (int n = 0; n <= 36; n++)
        {
            int number = n;
            var button = n == 0 ? BoardButton("0", teal, 0, 65, 47, 106) :
                BoardButton(n.ToString(), Reds.Contains(n) ? red : black,
                    51 + ((n - 1) / 3) * 55, 65 + (2 - (n - 1) % 3) * 36, 52, 34);
            button.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
            button.Click += (s,e) => RecordSpin(number);
            pockets[n] = button;
            board.Controls.Add(button);
        }

        for (int row = 0; row < 3; row++)
            AddBet(board, "Ряд " + (3 - row), Enumerable.Range(0,12).Select(i => 3 - row + 3 * i), teal,
                713, 65 + row * 36, 83, 34);

        for (int column = 0; column < 12; column++)
        {
            int start = 1 + column * 3;
            AddBet(board, start + "–" + (start + 2), Enumerable.Range(start,3), slate,
                51 + column * 55, 176, 52, 31);
        }
        board.Controls.Add(BoardLabel("", 0, 176, 50, 30));

        for (int dozen = 0; dozen < 3; dozen++)
        {
            int start = 1 + dozen * 12;
            AddBet(board, (dozen + 1) + "-я дюжина · " + start + "–" + (start + 11), Enumerable.Range(start,12), teal,
                51 + dozen * 220, 211, 217, 34);
        }

        AddBet(board, "1–18", Enumerable.Range(1,18), slate, 51, 250, 107, 34);
        AddBet(board, "Чётное", Enumerable.Range(1,36).Where(n => n % 2 == 0), slate, 161, 250, 107, 34);
        AddBet(board, "Чёрное", Enumerable.Range(1,36).Except(Reds), black, 271, 250, 107, 34);
        AddBet(board, "Красное", Reds, red, 381, 250, 107, 34);
        AddBet(board, "Нечётное", Enumerable.Range(1,36).Where(n => n % 2 != 0), slate, 491, 250, 107, 34);
        AddBet(board, "19–36", Enumerable.Range(19,18), slate, 601, 250, 107, 34);
        AddBet(board, "Зелёное", new[] {0}, teal, 713, 250, 83, 34);
        selectedBet = bets.Keys.First(button => button.Text == "Красное");
        stats = BoardLabel("", 0, 295, 796, 43);
        stats.ForeColor = ivory;
        board.Controls.Add(stats);
        board.Controls.Add(BoardLabel("Последние выпадения",0,342,350,28));
        history = new FlowLayoutPanel { Bounds = new Rectangle(0,372,796,40), WrapContents = false };
        var prediction = new GlassPanel { Bounds = new Rectangle(0,421,796,68) };
        pick = DashLabel("",12,3,768,32,14,Gold);
        pickDetail = DashLabel("",12,35,768,27,9,Muted);
        prediction.Controls.Add(pick);
        prediction.Controls.Add(pickDetail);
        board.Controls.Add(prediction);
        analysis = BoardLabel("",0,494,796,65);
        history.SizeChanged += (s,e) => ResizeHistory();
        board.Controls.Add(history);
        board.Controls.Add(analysis);
        verification = BoardLabel("",0,560,796,50);
        verification.ForeColor = Gold;
        board.Controls.Add(verification);
        var walletPanel=new Panel { BackColor=Ink, ForeColor=Color.White, Font=Font, Visible=false };
        page.Controls.Add(walletPanel);
        BuildWallet(walletPanel,()=>{walletPanel.Hide();ledgerPanel.Show();ledgerPanel.BringToFront();});
        FitPage(page,walletPanel,new Size(680,490),1.6);
        BuildCasinoLedger(ledgerPanel,()=>{ledgerPanel.Hide();board.Show();},
            ()=>{ledgerPanel.Hide();walletPanel.Show();walletPanel.BringToFront();});
        FitPage(page,ledgerPanel,new Size(680,490),1.6);
        FitPage(page,board,new Size(800,615),1.85);
        ReplayForecastChecks();
        RefreshSpins();
    }
    void AddBet(Panel board, string title, IEnumerable<int> numbers, Color fill, int x, int y, int width, int height)
    {
        var button = BoardButton(title, fill, x, y, width, height);
        if (width <= 52) button.Font = new Font(Font.FontFamily, 8, FontStyle.Regular);
        bets.Add(button, numbers.ToArray());
        button.Click += (s,e) => { selectedBet = button; RefreshSpins(); };
        board.Controls.Add(button);
    }
    static readonly int[] Reds = {1,3,5,7,9,12,14,16,18,19,21,23,25,27,30,32,34,36};
    static int CountRed() { return Reds.Distinct().Count(); }
    static string Chance(int numerator, int denominator)
    {
        return (100.0 * numerator / denominator).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + "%";
    }

    static string Estimate(double probability)
    {
        return probability.ToString("P2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
    }

    static int PocketColor(int number) { return number == 0 ? 0 : Reds.Contains(number) ? 1 : 2; }
    string ForecastNote()
    {
        int matches;
        double[] estimates = Forecast(spins,out matches);
        if (matches == 0) return "Для оценки модели пока нет похожих фрагментов.";
        Calibrate(estimates,forecastChecks,ModeName);
        var leader = LeadingGroup(estimates,ModeName);
        var group = bets[leader];
        double estimate = group.Sum(n => estimates[n]);
        var records = forecastChecks.Select(record => ModeCheck(record,ModeName))
            .Where(record => record.Length > 0).Select(record => record.Split('|')).ToArray();
        int hits = records.Count(fields => fields[0] == "1");
        int covered = records.Sum(fields => int.Parse(fields[1]));
        string status = records.Length == 0 ? "без проверок" : hits*37L < covered ? "проверка ниже базы" :
            "преимущество не подтверждено";
        return "Модель: " + leader.Text + " " + Estimate(estimate) + " · " + status;
    }

    void RefreshSpins()
    {
        int last = spins.Count == 0 ? -1 : spins[spins.Count - 1];
        var selectedNumbers = bets[selectedBet];
        var counts = new int[37];
        foreach (int number in spins) counts[number]++;
        var accent = Color.FromArgb(249, 203, 117);
        var border = Color.FromArgb(80, 94, 103);
        foreach (var bet in bets)
        {
            int count = spins.Count(n => bet.Value.Contains(n));
            bet.Key.FlatAppearance.BorderColor = bet.Key == selectedBet ? accent : border;
            bet.Key.FlatAppearance.BorderSize = bet.Key == selectedBet ? 2 : 1;
            rouletteTips.SetToolTip(bet.Key, "Базовый шанс " + Chance(bet.Value.Length,37) + " · в журнале " + count + "/" + spins.Count);
        }
        for (int n = 0; n < pockets.Length; n++)
        {
            pockets[n].FlatAppearance.BorderColor = n == last ? accent : selectedNumbers.Contains(n) ? Color.FromArgb(121, 190, 173) : border;
            pockets[n].FlatAppearance.BorderSize = n == last ? 3 : 1;
            int number = n;
            rouletteTips.SetToolTip(pockets[n], "Базовый шанс " + Chance(1,37) + " · выпадений " + counts[number]);
        }
        int hits = spins.Count(n => selectedNumbers.Contains(n));
        stats.Text = selectedBet.Text + "  ·  Базовый шанс " + Chance(selectedNumbers.Length,37) +
            "  ·  Выпадений в журнале " + hits + "/" + spins.Count +
            "\nБазовые шансы рассчитаны для равномерного колеса 0–36.";
        UpdateHistory();
        if (standardMode)
        {
            pick.Text = "Выбранное поле: " + selectedBet.Text;
            pickDetail.Text = "Выбери поле и внеси следующее число, чтобы проверить ставку.";
            analysis.Text = "Золотая точка — попадание. Красная — промах.";
        }
        else if (dozenMode)
        {
            pick.Text = "Шанс каждой дюжины: " + Chance(12,37);
            pickDetail.Text = ForecastNote();
            var layouts = Enumerable.Range(0,3).Select(dozen => Enumerable.Range(0,37)
                .Select(pocket => LayoutNet(pocket,dozen)).ToArray()).ToArray();
            analysis.Text = "Расклад " + (12+planCorners.Sum()) + " фишек · шанс чистого плюса: " +
                string.Join("  ·  ",layouts.Select((net,i) => (i+1) + "-я " + Chance(net.Count(n => n > 0),37))) +
                "\nПо расчётным выплатам 35:1 и 8:1 средний итог " + layouts[0].Average().ToString("+#,0;-#,0;0") +
                " $ за спин для каждой раскладки.";
        }
        else
        {
            pick.Text = "Шанс ставки 1:1: " + Chance(18,37);
            pickDetail.Text = ForecastNote();
            analysis.Text = "Серию 1–3–7… и лимит поля можно проверить в «Расклад и лимиты»." +
                "\nПроверка модели ниже показывает только её результаты на журнале.";
        }
        verification.Text = CheckSummary();
    }

    int shownSpinCount;
    string shownMode;
    void UpdateHistory()
    {
        if (shownSpinCount == spins.Count && shownMode == ModeName) return;
        shownMode = ModeName;
        history.SuspendLayout();
        try
        {
            if (spins.Count == 0 || spins.Count < shownSpinCount && shownSpinCount > 20)
            {
                while (history.Controls.Count > 0) history.Controls[0].Dispose();
                shownSpinCount = Math.Max(0,spins.Count-20);
            }
            while (shownSpinCount > spins.Count)
            {
                history.Controls[history.Controls.Count-1].Dispose();
                shownSpinCount--;
            }
            shownSpinCount = Math.Max(shownSpinCount,spins.Count-20);
            while (shownSpinCount < spins.Count)
            {
                if (history.Controls.Count >= 20) history.Controls[0].Dispose();
                int index = shownSpinCount++;
                int number = spins[index];
                Color fill = number == 0 ? Color.FromArgb(26,105,96) : Reds.Contains(number) ? Color.FromArgb(162,46,61) : Slate;
                var badge = (FluentButton)BoardButton(number.ToString(),fill,0,0,32,29);
                badge.TabStop = false;
                badge.Tag = index;
                history.Controls.Add(badge);
            }
            for (int i = 0; i < history.Controls.Count; i++)
            {
                var badge = (FluentButton)history.Controls[i];
                badge.Outline = i == history.Controls.Count-1 ? Gold : Color.FromArgb(101,107,129);
                string outcome = ModeCheck(forecastChecks[(int)badge.Tag],ModeName);
                badge.ResultDot = outcome.Length == 0 ? Color.Empty : outcome[0] == '1' ? Gold : Color.FromArgb(244,99,111);
                badge.Invalidate();
            }
            ResizeHistory();
        }
        finally { history.ResumeLayout(); }
    }

    void ResizeHistory()
    {
        if (history == null || history.ClientSize.Width < 1) return;
        int gap = Math.Max(2,history.ClientSize.Width/200);
        int width = Math.Max(16,(history.ClientSize.Width-20*gap)/20);
        int height = Math.Max(18,history.ClientSize.Height-8);
        history.SuspendLayout();
        foreach (Control badge in history.Controls)
        {
            badge.Size = new Size(width,height);
            badge.Margin = new Padding(0,2,gap,0);
        }
        history.ResumeLayout();
    }
}
