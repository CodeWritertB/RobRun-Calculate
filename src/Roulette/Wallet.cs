using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Media;
using System.Threading;

// Records actual bankroll denominations, pending wagers, and settled rounds.
partial class RobRunDesk : Form
{
    static readonly int[] WalletDenoms = {1000,5000,25000,50000,100000};
    readonly int[] wallet = new int[5];
    readonly List<string> walletHistory = new List<string>();
    readonly List<Tuple<int,int,int,int[],string,int>> walletBets = new List<Tuple<int,int,int,int[],string,int>>();
    long walletNet;
    long walletWon;
    string WalletPath { get { return Path.Combine(Folder,"roulette-wallet.txt"); } }

    void LoadWallet()
    {
        if (!File.Exists(WalletPath)) return;
        try
        {
            var lines=File.ReadAllLines(WalletPath);
            var header=lines[0].Split('|');
            if(header.Length!=7)return;
            for(int i=0;i<5;i++)int.TryParse(header[i],out wallet[i]);
            long.TryParse(header[5],out walletNet);
            long.TryParse(header[6],out walletWon);
            foreach(string line in lines.Skip(1))
            {
                if(!line.StartsWith("B|",StringComparison.Ordinal)){walletHistory.Add(line);continue;}
                var b=line.Split('|');
                if(b.Length!=7)continue;
                int index,count,pay;
                if(int.TryParse(b[1],out index)&&index>=0&&index<5&&int.TryParse(b[2],out count)&&count>0&&int.TryParse(b[3],out pay))
                    walletBets.Add(Tuple.Create(index,count,pay,b[4].Split(',').Select(int.Parse).ToArray(),b[5],WalletDenoms[index]));
            }
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
        catch(FormatException) { }
    }

    void SaveWallet()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var lines=new List<string>{string.Join("|",wallet)+"|"+walletNet+"|"+walletWon};
            lines.AddRange(walletHistory);
            lines.AddRange(walletBets.Select(b=>"B|"+b.Item1+"|"+b.Item2+"|"+b.Item3+"|"+string.Join(",",b.Item4)+"|"+b.Item5+"|1"));
            string temp=WalletPath+".tmp";
            File.WriteAllLines(temp,lines);
            if(File.Exists(WalletPath))File.Replace(temp,WalletPath,null);else File.Move(temp,WalletPath);
        }
        catch(IOException) { MessageBox.Show(this,"Не удалось сохранить банк рулетки."); }
        catch(UnauthorizedAccessException) { MessageBox.Show(this,"Не удалось сохранить банк рулетки."); }
    }

    void BuildWallet(Panel pane,Action back)
    {
        var pocketsList=Enumerable.Range(0,37).Select(n=>Tuple.Create(n.ToString(),new[]{n}))
            .Concat(bets.Select(pair=>Tuple.Create(pair.Key.Text,pair.Value)))
            .Concat(cornerFields.Select(numbers=>Tuple.Create(string.Join("/",numbers),numbers))).ToArray();
        pane.Controls.Add(DashLabel("Фишки и ставки раунда",12,5,630,33,16,Violet));
        var bins=new NumericUpDown[5];
        var total=DashLabel("",12,104,660,38,10,Gold);
        pane.Controls.Add(total);
        var log=new ListBox { Bounds=new Rectangle(12,265,652,155), BackColor=Slate, ForeColor=Color.White, HorizontalScrollbar=true };
        pane.Controls.Add(log);
        Action redraw=()=>{
            long balance=Enumerable.Range(0,5).Sum(i=>(long)wallet[i]*WalletDenoms[i]);
            long pending=walletBets.Sum(b=>(long)b.Item2*b.Item6);
            total.Text=string.Format("Банк {0:N0} $ · на столе {1:N0} $ · получено выплат {2:N0} $ · чистый итог {3:+#,0;-#,0;0} $",balance,pending,walletWon,walletNet);
            log.Items.Clear();
            foreach(var b in walletBets)log.Items.Add("На столе  "+b.Item5+" · "+b.Item2+" × "+b.Item6.ToString("N0"));
            foreach(var entry in Enumerable.Reverse(walletHistory).Take(100))log.Items.Add(entry);
        };
        bool filling=false;
        for(int i=0;i<5;i++)
        {
            int index=i;
            int x=12+i*130;
            pane.Controls.Add(DashLabel(WalletDenoms[i].ToString("N0")+" $",x,47,120,21,10,Muted));
            var field=new NumericUpDown { Bounds=new Rectangle(x,73,118,25), Maximum=1000000000, Value=Math.Max(0,wallet[i]), BackColor=Slate,ForeColor=Color.White };
            bins[i]=field; pane.Controls.Add(field);
            field.ValueChanged+=(s,e)=>{if(!filling){wallet[index]=(int)field.Value;SaveWallet();redraw();}};
        }
        var pick=new ComboBox { Bounds=new Rectangle(12,162,200,25), DropDownStyle=ComboBoxStyle.DropDownList };
        pick.Items.AddRange(pocketsList.Select(item=>(object)item.Item1).ToArray());pick.SelectedIndex=0;
        var denom=new ComboBox { Bounds=new Rectangle(220,162,100,25), DropDownStyle=ComboBoxStyle.DropDownList };
        denom.Items.AddRange(WalletDenoms.Select(n=>(object)n.ToString("N0")).ToArray());denom.SelectedIndex=0;
        var count=new NumericUpDown { Bounds=new Rectangle(328,162,80,25),Minimum=1,Maximum=200,Value=1 };
        var pay=new NumericUpDown { Bounds=new Rectangle(416,162,74,25),Maximum=1000,Value=35 };
        pick.SelectedIndexChanged+=(s,e)=>pay.Value=36/pocketsList[pick.SelectedIndex].Item2.Length-1;
        var add=BoardButton("Добавить",Slate,500,158,160,32);
        add.Click+=(s,e)=>{
            int index=denom.SelectedIndex, chips=(int)count.Value;
            var field=pocketsList[pick.SelectedIndex];
            long same=walletBets.Where(b=>b.Item5==field.Item1).Sum(b=>(long)b.Item2*b.Item6);
            if(walletBets.Where(b=>b.Item1==index).Sum(b=>b.Item2)+chips>wallet[index] || same+(long)chips*WalletDenoms[index]>200000)
            { MessageBox.Show(this,"Не хватает фишек этого номинала или превышен лимит поля.");return; }
            walletBets.Add(Tuple.Create(index,chips,(int)pay.Value,field.Item2,field.Item1,WalletDenoms[index]));
            SaveWallet();redraw();
        };
        pane.Controls.Add(DashLabel("Поле ставки                Номинал         Фишки      Чистый множитель",12,137,640,22,10,Muted));
        pane.Controls.Add(pick);pane.Controls.Add(denom);pane.Controls.Add(count);pane.Controls.Add(pay);pane.Controls.Add(add);
        var outcome=new NumericUpDown { Bounds=new Rectangle(12,219,75,25),Maximum=36 };
        var receipt=new NumericUpDown { Bounds=new Rectangle(128,219,112,25),Minimum=-1,Maximum=1000000000,Value=-1 };
        var close=BoardButton("Закрыть раунд",Slate,249,215,145,32);
        close.Click+=(s,e)=>{
            if(walletBets.Count==0)return;
            if(Enumerable.Range(0,5).Any(i=>walletBets.Where(b=>b.Item1==i).Sum(b=>b.Item2)>wallet[i]))
            {MessageBox.Show(this,"Запас фишек меньше уже внесённых ставок. Проверь банк.");return;}
            long stake=walletBets.Sum(b=>(long)b.Item2*b.Item6);
            long gross=receipt.Value>=0?(long)receipt.Value:walletBets.Where(b=>b.Item4.Contains((int)outcome.Value)).Sum(b=>(long)b.Item2*b.Item6*(b.Item3+1));
            if(gross%1000!=0){MessageBox.Show(this,"Введи выплату, кратную 1 000 $.");return;}
            foreach(var b in walletBets)wallet[b.Item1]-=b.Item2;
            long left=gross;
            for(int i=4;i>=0;i--){wallet[i]+=(int)(left/WalletDenoms[i]);left%=WalletDenoms[i];}
            walletHistory.Add(outcome.Value+" · "+string.Join(", ",walletBets.Select(b=>b.Item5+" × "+b.Item2))+
                " · ставка "+stake.ToString("N0")+" · выплата "+gross.ToString("N0")+" · итог "+(gross-stake).ToString("+#,0;-#,0;0")+(receipt.Value<0?" (расчёт)":""));
            walletNet+=gross-stake;walletWon+=gross;walletBets.Clear();
            filling=true;for(int i=0;i<5;i++)bins[i].Value=wallet[i];filling=false;
            SaveWallet();redraw();
        };
        var remove=BoardButton("Убрать последнюю",Slate,409,215,251,32);
        remove.Click+=(s,e)=>{if(walletBets.Count==0)return;walletBets.RemoveAt(walletBets.Count-1);SaveWallet();redraw();};
        pane.Controls.Add(DashLabel("Выпало          Выплата $ (−1 = расчёт)",12,195,640,22,9,Muted));
        pane.Controls.Add(outcome);pane.Controls.Add(receipt);pane.Controls.Add(close);pane.Controls.Add(remove);
        var ret=BoardButton("К банку и системам",Slate,12,439,220,35);ret.Click+=(s,e)=>back();pane.Controls.Add(ret);
        redraw();
    }
}
