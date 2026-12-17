using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Tracks UTC deadlines so timers survive application restarts.
partial class RobRunDesk : Form
{
    static int Grow(decimal bonus, bool reduction)
    {
        return (int)Math.Ceiling(reduction ? 3600 * (1 - bonus / 100) : 3600 / (1 + bonus / 100));
    }
    void StartCountdown(int id, decimal duration)
    {
        if (deadlines[id] > DateTime.UtcNow.Ticks &&
            MessageBox.Show(this, "Запустить отсчёт заново?", names[id], MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        deadlines[id] = DateTime.UtcNow.AddSeconds((double)duration * 60).Ticks;
        notified[id] = false;
        Save();
        RefreshTimers();
    }
    void StartFromProgress(int id, Func<decimal> duration, string[] tableLabels, Func<int,decimal> tableDuration)
    {
        using (var prompt = new Form { Text = "Остаток роста", StartPosition = FormStartPosition.CenterParent,
            BackColor = Ink, ClientSize = new Size(365,214), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, Font = Font })
        {
            int selected = -1;
            var table = BoardButton("Все столы",Slate,14,14,225,32);
            using (var menu = new DarkMenu())
            {
                menu.Items.Add("Все столы",null,(s,e) => { selected = -1; table.Text = "Все столы"; });
                for (int i = 0; i < tableLabels.Length; i++)
                {
                    int index = i;
                    menu.Items.Add(tableLabels[i],null,(s,e) => { selected = index; table.Text = tableLabels[index]; });
                }
                table.Click += (s,e) => menu.Show(table,new Point(0,table.Height));
                var progress = new TextBox { Bounds = new Rectangle(14,62,90,25), BackColor = Slate, ForeColor = Color.White, Text = "0" };
                var result = DashLabel("",14,97,337,32,12,Mint);
                var start = BoardButton("Запустить остаток",Slate,14,144,184,34);
                EventHandler update = (s,e) => {
                    decimal percent;
                    bool valid = decimal.TryParse(progress.Text.Replace(',','.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture,out percent) && percent >= 0 && percent <= 100;
                    int seconds = valid ? (int)Math.Ceiling((selected < 0 ? duration() : tableDuration(selected))*60*(100-percent)/100) : 0;
                    start.Enabled = valid && seconds > 0;
                    result.Text = valid ? seconds == 0 ? "Урожай готов" : "До сбора  " + TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss") :
                        "Введи процент от 0 до 100.";
                };
                menu.Closed += (s,e) => update(null,EventArgs.Empty);
                progress.TextChanged += update;
                start.Click += (s,e) => {
                    decimal percent = decimal.Parse(progress.Text.Replace(',','.'), System.Globalization.CultureInfo.InvariantCulture);
                    StartCountdown(id,(selected < 0 ? duration() : tableDuration(selected))*(100-percent)/100);
                    prompt.Close();
                };
                prompt.Controls.Add(table);
                prompt.Controls.Add(progress);
                prompt.Controls.Add(DashLabel("% текущего роста",114,60,205,27,10,Muted));
                prompt.Controls.Add(result); prompt.Controls.Add(start);
                update(null,EventArgs.Empty);
                prompt.ShowDialog(this);
            }
        }
    }


    void AddCountdown(Panel card, int id, int y, Func<decimal> duration)
    {
        countdown[id] = new MotionLabel { Bounds = new Rectangle(13,y,255,34), Font = new Font(Font.FontFamily,17,FontStyle.Bold),
            ForeColor = Mint, BackColor = Color.Transparent, AnimateDigits = true };
        card.Controls.Add(countdown[id]);
        var start = BoardButton("Запустить", Slate, 13,y+37,111,30);
        start.Click += (s,e) => StartCountdown(id,duration());
        var reset = BoardButton("Сброс", Slate, 132,y+37,75,30);
        reset.Click += (s,e) => { deadlines[id]=0; notified[id]=false; Save(); RefreshTimers(); };
        card.Controls.Add(start);
        card.Controls.Add(reset);
    }
    readonly long[,] benchDue = new long[2,6];
    readonly Button[,] benchClock = new Button[2,6];
    int soundChoice;
    readonly SystemSound[] alertSounds = {SystemSounds.Exclamation,SystemSounds.Asterisk,SystemSounds.Hand,SystemSounds.Question};
    string ExtraState { get { return Path.Combine(Folder,"bench-timers.txt"); } }
    void ChooseSound()
    {
        var menu = new DarkMenu();
        {
            string[] options = {"Восклицание","Системный сигнал","Ошибка","Вопрос","Без звука"};
            for (int i=0;i<options.Length;i++)
            {
                int choice=i;
                var entry = (ToolStripMenuItem)menu.Items.Add(options[i]);
                entry.Checked = choice == soundChoice;
                entry.Click += (s,e) => { soundChoice=choice; Save(); PlayAlert(); };
            }
            menu.Closed += (s,e) => menu.Dispose();
            menu.Show(Cursor.Position);

        }
    }

    void PlayAlert()
    {
        if (soundChoice < alertSounds.Length) alertSounds[soundChoice].Play();
    }
    void RefreshTimers()
    {
        long now = DateTime.UtcNow.Ticks;
        var ready = new List<string>();
        for (int i = 0; i < names.Length; i++)
        {
            if (countdown[i] == null) continue;
            if (deadlines[i] == 0) { countdown[i].Text = "—"; continue; }
            if (deadlines[i] <= now)
            {
                countdown[i].Text = "Пора забрать";
                if (!notified[i]) { ready.Add(names[i]); notified[i] = true; }
                if (i == 4)
                {
                    long interval = TimeSpan.FromMinutes(minutes[i]).Ticks;
                    deadlines[i] = now + interval - (now - deadlines[i]) % interval;
                    notified[i] = false;
                }
                continue;
            }
            var left = TimeSpan.FromSeconds(Math.Ceiling((deadlines[i] - now) / (double)TimeSpan.TicksPerSecond));
            countdown[i].Text = string.Format("{0:00}:{1:00}:{2:00}", (int)left.TotalHours, left.Minutes, left.Seconds);
        }
        for(int farm=0;farm<2;farm++)
            for(int table=0;table<6;table++)
            {
                long due=benchDue[farm,table];
                var button=benchClock[farm,table];
                if(due==0 || button==null) continue;
                if(due>now) button.Text=TimeSpan.FromSeconds(Math.Ceiling((due-now)/(double)TimeSpan.TicksPerSecond)).ToString(due-now>=TimeSpan.TicksPerHour ? @"h\:mm\:ss" : @"mm\:ss");
                else
                {
                    button.Text="Готов";
                    if(due>0){ready.Add("Ферма "+(farm+1)+" · стол "+(table+1));benchDue[farm,table]=-due;}
                }
            }
        if (ready.Count == 0) return;
        Save();
        PlayAlert();
        tray.ShowBalloonTip(10000, "ROB RUN • Пора забирать!", string.Join("\n", ready), ToolTipIcon.Warning);
    }
}
