using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Reads existing local save formats and writes state outside the installation folder.
partial class RobRunDesk : Form
{
    decimal ReadDuration(int i)
    {
        return storedMinutes[i] > 0 ? storedMinutes[i] : minutes[i];
    }
    string RoulettePreferences { get { return Path.Combine(Folder,"roulette-settings.txt"); } }
    void LoadRoulettePreferences()
    {
        try
        {
            if (!File.Exists(RoulettePreferences)) return;
            var fields = File.ReadAllText(RoulettePreferences).Split('|');
            dozenMode = fields[0] == "dozen";
            standardMode = fields[0] == "standard";
            for (int i = 0; i < planCorners.Length && i+1 < fields.Length; i++)
            {
                int chips;
                if (int.TryParse(fields[i+1],out chips) && chips >= 0 && chips <= 40) planCorners[i]=chips;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    void LoadExtra()
    {
        try
        {
            if (!File.Exists(ExtraState)) return;
            var fields = File.ReadAllText(ExtraState).Split('|');
            int choice;
            if (int.TryParse(fields[0],out choice) && choice >= 0 && choice <= alertSounds.Length) soundChoice=choice;
            for (int i=0;i<12 && i+1<fields.Length;i++) long.TryParse(fields[i+1],out benchDue[i/6,i%6]);
            if (fields.Length < 15) return;
            decimal amount;
            if(decimal.TryParse(fields[13],out amount) && amount>=0 && amount<=1000000000)sessionBank=amount;
            if(decimal.TryParse(fields[14],out amount) && amount>=1 && amount<=1000000000)chipValue=amount;
            for(int i=15;i<fields.Length;i++){
                var entry=fields[i].Split('~');
                if(entry.Length==2 && decimal.TryParse(entry[0],out amount)){sessionNet.Add(amount);sessionWins.Add(entry[1]=="1");}
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    string[] saved = new string[0];
    void LoadState()
    {
        try
        {
            if (!File.Exists(State)) return;
            saved = File.ReadAllLines(State);
            for (int i = 0; i < names.Length && i < saved.Length; i++)
            {
                var fields = saved[i].Split('|');
                if (fields.Length != 3) continue;
                decimal duration;
                if (decimal.TryParse(fields[0], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out duration) && duration >= 0.02m && duration <= 1440)
                    storedMinutes[i] = duration;
                long.TryParse(fields[1], out deadlines[i]);
                if (deadlines[i] < 0 || deadlines[i] > DateTime.MaxValue.Ticks) deadlines[i] = 0;
                notified[i] = fields[2] == "1";
            }
            if (saved.Length <= 6 && deadlines[3] > deadlines[0])
            {
                deadlines[0] = deadlines[3];
                notified[0] = notified[3];
            }
            deadlines[3] = 0; notified[3] = false; storedMinutes[3] = 0;
            if (saved.Length > 5)
                foreach (string value in saved[5].Split(',')) { int n; if (int.TryParse(value, out n) && n >= 0 && n <= 36) spins.Add(n); }
            for (int farm = 0; farm < 2 && saved.Length > 6 + farm; farm++)
            {
                var layout = saved[6+farm];
                if (layout.Length != 44) continue;
                farmBonus[farm] = layout[0] == '1';
                for (int table = 0; table < 6; table++)
                {
                    int module = layout[2+table]-'0';
                    if (module >= 0 && module < 8) modules[farm,table] = module;
                    for (int slot = 0; slot < 6; slot++)
                    {
                        int plant = layout[8+table*6+slot]-'0';
                        if (plant >= 0 && plant < 4) plants[farm,table,slot] = plant;
                    }
                }
            }
            for (int slot = 0; slot < 5 && saved.Length > 9 + slot; slot++)
            {
                var fields = saved[9+slot].Split(new[] {'|'},2);
                decimal rate;
                if (decimal.TryParse(fields[0],out rate) && rate >= 0 && rate <= 1000000000) businessRates[slot]=rate;
                if (fields.Length == 2) businessNames[slot]=fields[1];
            }
            for (int i = 0; i < spins.Count && saved.Length > 14+i; i++)
            {
                var fields = saved[14+i].Split('|');
                int covered;
                forecastChecks.Add(fields.Length >= 5 && int.TryParse(fields[1],out covered) && covered >= 1 && covered <= 37
                    ? saved[14+i] : "");
            }
        }
        catch (IOException) { MessageBox.Show("Не удалось прочитать сохранённые таймеры."); }
        catch (UnauthorizedAccessException) { MessageBox.Show("Нет доступа к сохранённым таймерам."); }
    }

    void Save()
    {
        if (loading) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var lines = Enumerable.Range(0,5).Select(i => ReadDuration(i).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + deadlines[i] + "|" + (notified[i] ? "1" : "0")).ToList();
            lines.Add(string.Join(",", spins));
            for (int farm = 0; farm < 2; farm++)
            {
                var layout = new System.Text.StringBuilder();
                layout.Append(farmBonus[farm] ? '1' : '0').Append('1');
                for (int table = 0; table < 6; table++) layout.Append(modules[farm,table]);
                for (int table = 0; table < 6; table++)
                    for (int slot = 0; slot < 6; slot++) layout.Append(plants[farm,table,slot]);
                lines.Add(layout.ToString());
            }
            lines.Add("");
            for (int slot = 0; slot < 5; slot++) lines.Add(businessRates[slot].ToString() + "|" +
                (businessNames[slot] ?? "").Replace("\r"," ").Replace("\n"," "));
            lines.AddRange(forecastChecks);
            File.WriteAllText(ExtraState,soundChoice+"|"+string.Join("|",benchDue.Cast<long>())+"|"+sessionBank+"|"+chipValue+
                "|"+string.Join("|",sessionNet.Select((net,index)=>net+"~"+(sessionWins[index]?"1":"0"))));
            File.WriteAllText(RoulettePreferences,ModeName + "|" + string.Join("|",planCorners));
            string temp = State + ".tmp";
            File.WriteAllLines(temp, lines);
            if (File.Exists(State)) File.Replace(temp, State, null); else File.Move(temp, State);
        }
        catch (IOException) { MessageBox.Show("Не удалось сохранить данные ROB RUN."); }
        catch (UnauthorizedAccessException) { MessageBox.Show("Нет доступа к папке сохранений ROB RUN."); }
    }
}
