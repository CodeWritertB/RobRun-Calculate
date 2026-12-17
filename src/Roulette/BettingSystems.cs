using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Calculates staking progressions and hypothetical payouts.
partial class RobRunDesk : Form
{
    int LayoutNet(int pocket, int chosenDozen)
    {
        bool single = pocket > 0 && (pocket-1)/12 == chosenDozen;
        int corners = Enumerable.Range(0,cornerFields.Length).Where(i => cornerFields[i].Contains(pocket)).Sum(i => planCorners[i]);
        return 5000*((single ? 36 : 0)+9*corners-12-planCorners.Sum());
    }
    readonly int[][] cornerFields = {
        new[] {26,27,29,30}, new[] {25,26,28,29}, new[] {32,33,35,36},
        new[] {31,32,34,35}, new[] {29,30,32,33}, new[] {28,29,31,32}
    };
    int planDozen = 2;
    readonly int[] planCorners = {1,1,1,1,1,1};
    int planStep;

    void BettingPlan()
    {
        const int chip = 5000, cap = 200000;
        using (var dialog = new Form { Text = "ROB RUN • Режимы ставок", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(720,550), BackColor = Ink, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false })
        {
            var tabs = new ContentTabs { Bounds = new Rectangle(12,55,696,480) };
            dialog.Controls.Add(tabs);
            var customTab = new TabPage { BackColor = Ink };
            var sequenceTab = new TabPage { BackColor = Ink };
            tabs.TabPages.Add(customTab); tabs.TabPages.Add(sequenceTab);
            var customButton = BoardButton("Моя раскладка",Slate,15,12,175,33);
            var sequenceButton = BoardButton("Серия 1 → 3 → 7",Slate,198,12,175,33);
            customButton.Click += (s,e) => tabs.SelectedIndex = 0;
            sequenceButton.Click += (s,e) => tabs.SelectedIndex = 1;
            dialog.Controls.Add(customButton); dialog.Controls.Add(sequenceButton);
            tabs.SelectedIndex = 0;

            customTab.Controls.Add(DashLabel("Дюжина · одна фишка на каждое число",4,1,670,28,12,Violet));
            var dozen = new Button[3];
            var corners = new NumericUpDown[cornerFields.Length];
            var amounts = new Label[37];
            var output = DashLabel("",4,364,680,72,10,Gold);
            var basis = DashLabel("Чистый результат за спин · условные выплаты 35:1 на число и 8:1 на перекрёсток",4,220,680,30,9,Muted);
            customTab.Controls.Add(basis);
            customTab.Controls.Add(output);
            Action recalc = () => {
                for (int i = 0; i < dozen.Length; i++)
                {
                    dozen[i].FlatAppearance.BorderColor = planDozen == i ? Violet : Slate;
                    dozen[i].Invalidate();
                }
                int stake = chip*(12+planCorners.Sum());
                var profits = new int[37];
                int covered = 0;
                for (int n = 0; n <= 36; n++)
                {
                    bool single = n >= 1 && (n-1)/12 == planDozen;
                    int cornerChips = Enumerable.Range(0,cornerFields.Length)
                        .Where(i => cornerFields[i].Contains(n)).Sum(i => planCorners[i]);
                    if (single || cornerChips > 0) covered++;
                    int net = chip*((single ? 36 : 0)+9*cornerChips)-stake;
                    profits[n] = net;
                    amounts[n].ForeColor = net > 0 ? Mint : net < 0 ? Color.FromArgb(245,139,145) : Muted;
                    amounts[n].Text = n + ": " + net.ToString("+#,0;-#,0;0");
                }
                int green = profits.Count(result => result > 0);
                int neutral = profits.Count(result => result == 0);
                output.Text = string.Format("Ставка {0:N0} $ · {1} фишек · покрытие {2}/37\nПрибыль {3}/37 ({4}) · в ноль {5}/37 · убыток {6}/37\nПосле раскладки из 86 фишек: {7} {8}",
                    stake,stake/chip,covered,green,Chance(green,37),neutral,37-green-neutral,
                    Math.Abs(86-stake/chip),stake/chip > 86 ? "фишек не хватает" : "фишек останется");
            };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                dozen[i] = BoardButton((i+1) + "-я · " + (i*12+1) + "–" + (i*12+12),Slate,4+i*148,34,140,31);
                dozen[i].Click += (s,e) => { planDozen=index; recalc(); };
                customTab.Controls.Add(dozen[i]);
            }
            customTab.Controls.Add(DashLabel("Перекрёстки · число фишек на каждом поле",4,76,670,26,11,Muted));
            for (int i = 0; i < corners.Length; i++)
            {
                int index = i, x = 4+(i%3)*224, y = 110+(i/3)*45;
                customTab.Controls.Add(DashLabel(string.Join(" / ",cornerFields[i]),x,y,138,29,10,Color.Gainsboro));
                corners[i] = new NumericUpDown { Bounds = new Rectangle(x+142,y+2,57,25), BackColor = Slate, ForeColor = Color.White,
                    Minimum = 0, Maximum = cap/chip, Value = planCorners[i] };
                corners[i].ValueChanged += (s,e) => { planCorners[index]=(int)corners[index].Value; recalc(); };
                customTab.Controls.Add(corners[i]);
            }
            for (int n = 0; n <= 36; n++)
            {
                amounts[n] = DashLabel("",4+(n%10)*68,250+(n/10)*26,68,25,8,Muted);
                customTab.Controls.Add(amounts[n]);
            }
            recalc();

            sequenceTab.Controls.Add(DashLabel("Серия после проигрышей",4,1,670,32,14,Violet));
            sequenceTab.Controls.Add(DashLabel("Размер следующей ставки на одном поле при выплате 1:1",4,38,675,30,10,Muted));
            var sequence = DashLabel("",4,108,680,268,12,Gold);
            sequenceTab.Controls.Add(sequence);
            var losses = new NumericUpDown { Bounds = new Rectangle(247,73,60,27), BackColor = Slate, ForeColor = Color.White,
                Minimum = 0, Maximum = 12, Value = planStep };
            sequenceTab.Controls.Add(DashLabel("Проигрышей подряд",4,71,235,30,11,Color.Gainsboro));
            sequenceTab.Controls.Add(losses);
            Action updateSequence = () => {
                planStep = (int)losses.Value;
                int required = ((1 << (planStep+1))-1)*chip;
                int spent = 0;
                for (int i = 0; i < planStep; i++) spent += Math.Min(cap,((1 << (i+1))-1)*chip);
                int bankroll = Math.Max(0,86*chip-spent);
                int allowed = Math.Min(bankroll,Math.Min(cap,required));
                sequence.Text = string.Format("По схеме: {0:N0} $ · {1} фишек\nМаксимум с учётом лимита и остатка: {2:N0} $\nУже проиграно в серии: {3:N0} $\nОстаток от 86 фишек: {4:N0} $\n{5}",
                    required,required/chip,allowed,spent,bankroll,
                    required > cap ? "Лимит поля 200 000 $ достигнут. Полную ставку поставить нельзя." :
                    required > bankroll ? "Остатка не хватает для полной ставки." : "Лимит поля: 40 фишек.");
            };
            losses.ValueChanged += (s,e) => updateSequence();
            updateSequence();
            dialog.ShowDialog(this);
        }
    }
    readonly List<decimal> sessionNet = new List<decimal>();
    readonly List<bool> sessionWins = new List<bool>();
    decimal sessionBank = 86;
    decimal chipValue = 5000;

    static decimal NextUnits(int system, IList<bool> wins)
    {
        decimal units=1, prev=1;
        int streak=0;
        var line=new List<decimal>{1,2,3,4};
        foreach (bool win in wins)
        {
            switch (system)
            {
                case 1: units=win ? 1 : Math.Min(units*2,1000000000); break;
                case 2:
                    streak=win ? streak+1 : 0;
                    if (streak==3) streak=0;
                    units=1 << streak;
                    break;
                case 3: streak=win ? Math.Max(0,streak-2) : streak+1; break;
                case 4:
                    if (win) { line.RemoveAt(0); if (line.Count>0) line.RemoveAt(line.Count-1); }
                    else line.Add(Math.Min(1000000000,line.Count==1 ? line[0] : line[0]+line[line.Count-1]));
                    if (line.Count==0) line.AddRange(new decimal[]{1,2,3,4});
                    break;
                case 5: units=win ? 1 : Math.Min(units*2+1,1000000000); break;
                case 6: units=win ? Math.Max(1,units-1) : units+1; break;
            }
        }
        if (system==3) for(int i=1;i<streak;i++) { decimal sum=Math.Min(1000000000,units+prev); prev=units; units=sum; }
        if (system==4) return line.Count==1 ? line[0] : line[0]+line[line.Count-1];
        return units;
    }
    void BuildCasinoLedger(Panel dialog, Action back, Action openWallet)
    {
            Func<string,int,int,ComboBox> list = (title,x,y) => {
                dialog.Controls.Add(DashLabel(title,x,y,205,23,10,Muted));
                var field=new ComboBox { Bounds=new Rectangle(x,y+24,205,26), DropDownStyle=ComboBoxStyle.DropDownList, BackColor=Slate, ForeColor=Color.White };
                dialog.Controls.Add(field); return field;
            };
            Func<string,int,int,decimal,decimal,NumericUpDown> number=(title,x,y,min,initial)=>{
                dialog.Controls.Add(DashLabel(title,x,y,205,23,10,Muted));
                var field=new NumericUpDown { Bounds=new Rectangle(x,y+24,205,26), Minimum=min, Maximum=1000000000, Value=initial,
                    BackColor=Slate, ForeColor=Color.White, ThousandsSeparator=true };
                dialog.Controls.Add(field); return field;
            };
            var system=list("Распределение ставок",15,12);
            system.Items.AddRange(new object[]{"Ровная ставка","Мартингейл","Парлай · три победы","Фибоначчи","Лабушер · 1, 2, 3, 4","Серия 1–3–7","Д’Аламбер"});
            var fields=list("Поле ставки",235,12);
            var choices=bets.OrderBy(pair=>pair.Value.Length==18 ? 0 : 1).ToArray();
            fields.Items.AddRange(choices.Select(pair=>(object)pair.Key.Text.Replace("Ряд","Столбец")).ToArray());
            var bank=number("Стартовый банк, фишек",455,12,0,sessionBank);
            var value=number("Стоимость фишки",15,78,1,chipValue);
            var units=number("Базовая ставка, фишек",235,78,1,1);
            var stake=number("Фактическая ставка, фишек",455,78,1,1);
            var result=number("Выпавшее число 0–36",15,144,0,0);
            result.Maximum=36;
            var payout=number("Чистая выплата за 1 фишку",235,144,0,1);
            var totals=DashLabel("",15,258,650,124,11,Gold);
            dialog.Controls.Add(totals);
            Action render=()=>{
                decimal balance=bank.Value+sessionNet.Sum();
                decimal next=units.Value*NextUnits(system.SelectedIndex,sessionWins);
                decimal max=Math.Max(0,Math.Min(balance,decimal.Floor(200000/value.Value)));
                bool compatible=system.SelectedIndex==0 || choices[fields.SelectedIndex].Value.Length==18;
                totals.Text=string.Format("Банк {0:N0} фишек  ·  Чистый итог {1:+#,0;-#,0;0} фишек ({2:+#,0;-#,0;0} $)\n" +
                    "{3}\nЛимит доступной ставки {4:N0} фишек · записано спинов {5}\nРазмер ставки меняет риск. Гарантированной прибыли нет.",
                    balance,sessionNet.Sum(),sessionNet.Sum()*value.Value,
                    compatible ? "Следующая по системе: "+next.ToString("N0")+(next>max ? " (выше лимита или банка)" : " фишек") :
                    "Для прогрессии выбери поле 1:1. По этому полю доступна ровная ставка.",
                    max,sessionNet.Count);
            };
            fields.SelectedIndexChanged+=(s,e)=>{ payout.Value=36/choices[fields.SelectedIndex].Value.Length-1; if(system.SelectedIndex>=0)render(); };
            fields.SelectedIndex=0;
            system.SelectedIndex=0;
            foreach(var field in new[]{bank,value,units,stake,payout}) field.ValueChanged+=(s,e)=>render();
            system.SelectedIndexChanged+=(s,e)=>render();
            var add=BoardButton("Записать ставку",Slate,455,167,205,28);
            add.Click+=(s,e)=>{
                if(stake.Value>bank.Value+sessionNet.Sum() || stake.Value*value.Value>200000) {
                    MessageBox.Show(this,"Ставка выше банка или лимита 200 000 $ на поле."); return;
                }
                bool hit=choices[fields.SelectedIndex].Value.Contains((int)result.Value);
                sessionNet.Add(hit ? stake.Value*payout.Value : -stake.Value);
                sessionWins.Add(hit);
                Save(); render();
            };
            var undo=BoardButton("Отменить запись",Slate,15,212,190,30);
            undo.Click+=(s,e)=>{if(sessionNet.Count>0){sessionNet.RemoveAt(sessionNet.Count-1);sessionWins.RemoveAt(sessionWins.Count-1);Save();render();}};
            var reset=BoardButton("Новая сессия",Slate,235,212,190,30);
            reset.Click+=(s,e)=>{if(MessageBox.Show(this,"Очистить итог текущей сессии?","Казино",MessageBoxButtons.YesNo)==DialogResult.Yes){sessionNet.Clear();sessionWins.Clear();Save();render();}};
            var apply=BoardButton("Взять размер по системе",Slate,455,212,205,30);
            apply.Click+=(s,e)=>{
                if(system.SelectedIndex!=0 && choices[fields.SelectedIndex].Value.Length!=18)return;
                decimal next=units.Value*NextUnits(system.SelectedIndex,sessionWins);
                if(next>bank.Value+sessionNet.Sum() || next*value.Value>200000){
                    MessageBox.Show(this,"Размер по системе выше банка или лимита поля.");return;
                }
                stake.Value=next;
            };
            dialog.Controls.Add(apply); dialog.Controls.Add(add); dialog.Controls.Add(undo); dialog.Controls.Add(reset);
            dialog.Controls.Add(DashLabel("Выплату можно сверить с игрой и поправить. Вноси фактически поставленные фишки.",15,385,655,35,10,Muted));
            var returnButton=BoardButton("К столу рулетки",Slate,15,440,185,34);
            returnButton.Click+=(s,e)=>back();
            dialog.Controls.Add(returnButton);
            var walletButton=BoardButton("Фишки и ставки раунда",Slate,230,440,230,34);
            walletButton.Click+=(s,e)=>openWallet();
            dialog.Controls.Add(walletButton);
            bank.ValueChanged+=(s,e)=>{sessionBank=bank.Value;Save();};
            value.ValueChanged+=(s,e)=>{chipValue=value.Value;Save();};
            render();
    }
}
