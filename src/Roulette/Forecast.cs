using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Evaluates experimental estimates chronologically to avoid using future outcomes.
partial class RobRunDesk : Form
{
    readonly List<string> forecastChecks = new List<string>();
    Button LeadingGroup(double[] estimates, string mode)
    {
        return bets.Where(pair => mode == "dozen" ? pair.Key.Text.Contains("дюжина") : pair.Value.Length == 18)
            .OrderByDescending(pair => pair.Value.Sum(n => estimates[n])).First().Key;
    }
    static string ModeCheck(string record, string mode)
    {
        foreach (string entry in record.Split('	'))
        {
            var fields = entry.Split('|');
            if (fields.Length == 6 && fields[5] == mode) return entry;
        }
        return "";
    }

    string BuildCheck(IList<int> prior, int number, IList<string> checks, string mode)
    {
        int matches;
        var estimates = Forecast(prior,out matches);
        if (matches == 0 && mode != "standard") return "";
        Calibrate(estimates,checks,mode);
        var leader = mode == "standard" ? selectedBet : LeadingGroup(estimates,mode);
        var numbers = bets[leader];
        double estimate = numbers.Sum(n => estimates[n]);
        return (numbers.Contains(number) ? "1" : "0") + "|" + numbers.Length + "|" +
            (mode == "standard" ? Chance(numbers.Length,37) : Estimate(estimate)) + "|" + leader.Text + "|" + number + "|" + mode;
    }

    // Replay in chronological order so each estimate sees only earlier spins.
    void ReplayForecastChecks()
    {
        var prior = new List<int>();
        var checks = new List<string>();
        for (int i = 0; i < spins.Count; i++)
        {
            string record = forecastChecks[i];
            foreach (string mode in new[] {"series","dozen"})
            {
                if (ModeCheck(record,mode).Length > 0) continue;
                string result = BuildCheck(prior,spins[i],checks,mode);
                if (result.Length == 0) continue;
                record = record.Length == 0 ? result : record + "\t" + result;
                replayNeedsSave = true;
            }
            forecastChecks[i] = record;
            checks.Add(record);
            prior.Add(spins[i]);
        }
    }

    bool replayNeedsSave;
    static void Calibrate(double[] estimates, IList<string> checks, string mode)
    {
        const double basis = 1.0/37;
        double baselineLoss = 0, modelLoss = 0;
        int valid = 0;
        for (int i = checks.Count-1; i >= 0 && valid < 100; i--)
        {
            var fields = ModeCheck(checks[i],mode).Split('|');
            int coverage;
            double chance;
            if (fields.Length < 5 || fields.Length == 6 && fields[5] == "standard" || !int.TryParse(fields[1],out coverage) ||
                !double.TryParse(fields[2].Replace("%","").Trim(),System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),out chance)) continue;
            double result = fields[0] == "1" ? 1 : 0;
            baselineLoss += Math.Pow(result-coverage*basis,2);
            modelLoss += Math.Pow(result-chance/100,2);
            valid++;
        }
        // Keep early estimates close to baseline and further shrink them when checked forecasts perform worse.
        double strength = (valid+4.0)/(valid+16.0);
        if (modelLoss > baselineLoss) strength *= (baselineLoss+2)/(modelLoss+2);
        for (int i = 0; i < estimates.Length; i++) estimates[i] = basis + strength*(estimates[i]-basis);
    }

    void RecordSpin(int number)
    {
        var modes = standardMode ? new[] {"series","dozen","standard"} : new[] {"series","dozen"};
        forecastChecks.Add(string.Join("\t",modes.Select(mode => BuildCheck(spins,number,forecastChecks,mode)).Where(record => record.Length > 0)));
        spins.Add(number);
        Save();
        RefreshSpins();
    }

    string CheckSummary()
    {
        string mode = ModeName;
        var records = forecastChecks.Select(value => ModeCheck(value,mode)).Where(value => value.Length > 0)
            .Select(value => value.Split('|')).ToArray();
        if (records.Length == 0) return "Проверка появится после спина с зафиксированной группой.";
        int hits = records.Count(fields => fields[0] == "1");
        var last = records[records.Length-1];
        int covered = records.Sum(fields => int.Parse(fields[1]));
        string comparison = hits * 37L < covered ? " · ниже базы" : hits * 37L > covered ? " · выше базы" : " · на уровне базы";
        return (standardMode ? "Выбранные ставки: " : "Проверка модели: ") + hits + "/" + records.Length +
            " (" + Chance(hits,records.Length) + ")  ·  База " + Chance(covered,37*records.Length) + comparison +
            "\nПоследняя проверка: " + last[3] + " → " + last[4] + " · " + (last[0] == "1" ? "попадание" : "промах");
    }
    static double[] Forecast(IList<int> results, out int matches)
    {
        var weights = Enumerable.Repeat(18.5 / 37,37).ToArray();
        matches = 0;
        int last = results.Count - 1;
        for (int i = Math.Max(0,last-500); i < last; i++)
        {
            double weight = 0;
            for (int depth = 0; depth < 3 && i >= depth && last >= depth; depth++)
            {
                int current = results[last-depth], past = results[i-depth];
                if (PocketColor(current) != PocketColor(past)) break;
                double resemblance = 0.3;
                if (current == past) resemblance = 1.6;
                else if (current > 0 && past > 0)
                {
                    if ((current-1)/12 == (past-1)/12) resemblance += 0.25;
                    if ((current-1)%3 == (past-1)%3) resemblance += 0.2;
                    if (current%2 == past%2) resemblance += 0.15;
                }
                weight += resemblance * (depth+1);
            }
            if (weight == 0) continue;
            weights[results[i+1]] += weight;
            matches++;
        }
        double total = weights.Sum();
        return weights.Select(weight => weight/total).ToArray();
    }
}
