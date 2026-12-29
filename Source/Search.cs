using System;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Collections.Concurrent;

partial class BusLab {
 class FoundSlave {
  public int id,baud,fc,reg,ms; public string fmt,result;
 }
 void ApplySearch(List<FoundSlave> hits){
  int before=feed.devices.Count;
  speed.SelectedItem=hits[0].baud.ToString();fmt.SelectedItem=hits[0].fmt;
  marked.Clear();
  foreach(var h in hits){
   var d=feed.Get(h.id);marked.Add(h.id);
   d.probeFc=h.fc==4?4:3;d.probeReg=h.reg;
   int raw;d.probeValue=h.result!=null&&h.result.StartsWith("RAW ")&&int.TryParse(h.result.Substring(4),out raw)?(int?)raw:null;
  }
  SelectId(hits[0].id);paused=false;hold.Text="Пауза экрана";PaintAll();
  note.Text="Новых ID: "+(feed.devices.Count-before)+" • отмечено: "+marked.Count+". Откройте «Опрос» для чтения RAW или назначьте профиль.";
 }
 class SlaveSearch:Form {
  readonly string name,format;readonly int baud;
  NumericUpDown lo,hi,reg,timeout;
  CheckBox rates,formats,fc3,fc4;
  Button start,add;
  Label status;ProgressBar bar;
  Grid table=new Grid();
  ConcurrentQueue<FoundSlave> queue=new ConcurrentQueue<FoundSlave>();
  System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
  public List<FoundSlave> Chosen=new List<FoundSlave>();
  volatile bool cancel; volatile string state="";volatile int done; int total;
  bool closing;Thread thread;
  T Put<T>(T c,int x,int y,int w,int h=29)where T:Control{c.SetBounds(x,y,w,h);Controls.Add(c);return c;}
  NumericUpDown Number(string title,int x,int min,int max,int val){
   Put(new Label{Text=title},x,18,116);
   return Put(new NumericUpDown{Minimum=min,Maximum=max,Value=val},x,42,110);
  }
  public SlaveSearch(string port,string speed,string fmt){
   name=port;baud=int.Parse(speed);format=fmt;
   Text="Поиск слейвов   /   "+port+"   •   "+speed+" "+fmt+"   /   Modbus RTU";
   StartPosition=FormStartPosition.CenterParent;Font=new Font("Segoe UI",10);
   ClientSize=new Size(846,532);MinimumSize=Size;
   lo=Number("ID от",16,1,247,1);hi=Number("ID до",140,1,247,247);
   reg=Number("Регистр DEC",264,0,65535,0);timeout=Number("Таймаут, мс",388,50,5000,250);
   fc3=Put(new CheckBox{Text="FC03",Checked=true},517,38,75);
   fc4=Put(new CheckBox{Text="FC04",Checked=true},595,38,75);
   start=Put(new Button{Text="Найти",BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat},684,26,145,44);
   rates=Put(new CheckBox{Text="Все скорости (1200–115200)"},16,78,250);
   formats=Put(new CheckBox{Text="Все форматы (8N1, 8E1, 8O1, 8N2)"},276,78,310);
   Put(new Label{Text="Только чтение • 1 слово",ForeColor=Color.Teal},638,83,203);
   Put(new Label{Text="Отдельная линия без другого мастера. Исключение Modbus подтверждает адрес. Профиль выбираете вручную."},16,114,820);
   Put(table,16,145,813,256);table.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
   table.RowHeadersVisible=table.AllowUserToAddRows=table.AllowUserToDeleteRows=false;
   table.BackgroundColor=Color.White;table.RowTemplate.Height=28;table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
   table.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="Взять",Width=58});
   foreach(var title in new[]{"ID","Бод","Формат","FC","Регистр","Ответ","мс"}){
    table.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=title,ReadOnly=true,Width=title=="Ответ"?245:87,SortMode=DataGridViewColumnSortMode.NotSortable});
   }
   table.Columns[6].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
   bar=Put(new ProgressBar(),16,411,813,10);bar.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
   status=Put(new Label{Text="По умолчанию используются параметры главного окна. Для быстрого теста задай ID 1–32."},16,430,812,46);
   status.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
   var all=Put(new Button{Text="Все"},16,479,88,37);var none=Put(new Button{Text="Снять все"},110,479,110,37);
   all.Anchor=none.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
   all.Click+=delegate{Mark(true);};none.Click+=delegate{Mark(false);};
   add=Put(new Button{Text="Добавить в проект",Enabled=false},592,479,237,37);add.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
   add.Click+=delegate{AcceptRows();};start.Click+=delegate{if(thread==null)BeginSearch();else StopSearch();};
   timer.Interval=120;timer.Tick+=delegate{UpdateSearch();};
   FormClosing+=(s,e)=>{if(thread!=null){e.Cancel=true;closing=true;StopSearch();}};
   Disposed+=delegate{cancel=true;timer.Dispose();};
  }
  void Mark(bool value){table.EndEdit();foreach(DataGridViewRow r in table.Rows)r.Cells[0].Value=value;}
  void AcceptRows(){
   table.EndEdit();var rows=table.Rows.Cast<DataGridViewRow>().Where(x=>Convert.ToBoolean(x.Cells[0].Value)).Select(x=>(FoundSlave)x.Tag).ToList();
   if(rows.Count==0){status.Text="Отметьте адреса для добавления.";return;}
   if(rows.Any(h=>h.baud!=rows[0].baud||h.fmt!=rows[0].fmt)){status.Text="В проекте одна линия. Оставьте одну скорость и один формат.";return;}
   if((baud!=rows[0].baud||format!=rows[0].fmt)&&MessageBox.Show(this,"Изменить параметры всей линии проекта на "+rows[0].baud+" "+rows[0].fmt+"?","Параметры проекта",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
   Chosen=rows;DialogResult=DialogResult.OK;
  }
  void StopSearch(){cancel=true;start.Enabled=false;state="Останавливаю поиск…";}
  void BeginSearch(){
   int first=(int)lo.Value,last=(int)hi.Value,r=(int)reg.Value,wait=(int)timeout.Value;
   if(last<first||(!fc3.Checked&&!fc4.Checked)){status.Text="Проверьте диапазон ID и отметьте хотя бы одну функцию.";return;}
   int[] speeds=(rates.Checked?new[]{baud,9600,4800,19200,38400,57600,115200,2400,1200}:new[]{baud}).Distinct().ToArray();
   string[] modes=(formats.Checked?new[]{format,"8N1","8E1","8O1","8N2"}:new[]{format}).Distinct().ToArray();
   int[] funcs=fc3.Checked?(fc4.Checked?new[]{3,4}:new[]{3}):new[]{4};
   total=speeds.Length*modes.Length*(last-first+1);
   double seconds=speeds.Sum(b=>modes.Length*(last-first+1)*funcs.Length*(wait+130000.0/b+6)/1000.0);
   if(MessageBox.Show(this,name+" • ID "+first+"–"+last+" • регистр "+r+"\nПри молчании линии ориентировочно "+(seconds<60?Math.Ceiling(seconds)+" с":Math.Ceiling(seconds/60)+" мин")+".\nУбедитесь, что другой мастер отключён. Начать поиск?","Чтение Modbus RTU",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
   table.Rows.Clear();done=0;cancel=false;bar.Value=0;bar.Maximum=total;add.Enabled=false;
   foreach(var c in new Control[]{lo,hi,reg,timeout,rates,formats,fc3,fc4})c.Enabled=false;
   start.Text="Стоп";state="Открытие "+name;
   thread=new Thread(()=>Search(first,last,r,wait,speeds,modes,funcs)){IsBackground=true};thread.Start();timer.Start();
  }
  void UpdateSearch(){
   FoundSlave h;
   while(queue.TryDequeue(out h)){
    var row=table.Rows[table.Rows.Add(true,h.id,h.baud,h.fmt,h.fc.ToString("00"),h.reg,h.result,h.ms)];row.Tag=h;
   }
   bar.Value=Math.Min(done,total);status.Text=done+" / "+total+"   •   найдено "+table.Rows.Count+"   •   "+state;
   if(thread.IsAlive||!queue.IsEmpty)return;
   timer.Stop();thread=null;if(closing){Close();return;}
   foreach(var c in new Control[]{lo,hi,reg,timeout,rates,formats,fc3,fc4,start})c.Enabled=true;
   start.Text="Найти";add.Enabled=table.Rows.Count>0;
  }
  public static byte[] Query(int id,int fc,int reg){
   if(id<1||id>247||(fc!=3&&fc!=4)||reg<0||reg>65535)throw new ArgumentException();
   return Wire.Pack((byte)id,(byte)fc,(byte)(reg>>8),(byte)reg,0,1);
  }
  public static string Decode(List<byte> b,byte[] q){
   if(b.Count>=8&&b.Skip(b.Count-8).SequenceEqual(q)){b.Clear();return null;}
   foreach(int n in new[]{5,7}){
    int i=b.Count-n;if(i<0||b[i]!=q[0])continue;
    if(n==5?b[i+1]!=(q[1]|128):b[i+1]!=q[1]||b[i+2]!=2)continue;
    if(!Wire.Pack(b.GetRange(i,n-2).ToArray()).SequenceEqual(b.Skip(i)))continue;
    return n==5?"Исключение "+b[i+2].ToString("X2"):"RAW "+(256*b[i+3]+b[i+4]);
   }
   return null;
  }
  void Search(int first,int last,int r,int wait,int[] speeds,string[] modes,int[] funcs){
   try{
    foreach(int b in speeds)foreach(string m in modes){
     if(cancel)break;
     using(var p=Make(name,b,m)){
      p.ReadTimeout=15;p.WriteTimeout=400;p.Open();
      for(int id=first;id<=last&&!cancel;id++){
       FoundSlave hit=null;
       foreach(int f in funcs){
        if(cancel)break;
        state=b+" "+m+" • ID "+id+" • FC0"+f;
        byte[] q=Query(id,f,r);Thread.Sleep(Math.Max(5,44000/b));if(cancel)break;
        p.DiscardInBuffer();p.Write(q,0,q.Length);var sw=Stopwatch.StartNew();var buf=new List<byte>();
        while(!cancel&&sw.ElapsedMilliseconds<wait+88000/b){
         try{buf.Add((byte)p.ReadByte());}catch(TimeoutException){continue;}
         if(buf.Count>16)buf.RemoveAt(0);
         string value=Decode(buf,q);if(value==null)continue;
         hit=new FoundSlave{id=id,fc=f,reg=r,baud=b,fmt=m,ms=(int)sw.ElapsedMilliseconds,result=value};break;
        }
        if(hit!=null&&hit.result.StartsWith("RAW"))break;
       }
       if(hit!=null)queue.Enqueue(hit);
       if(!cancel)done++;
      }
      state="Закрытие "+name;
     }
    }
    state=cancel?"Поиск остановлен":"Готово";
   }catch(Exception e){state=name+" • "+e.Message;}
  }
 }
 void TestSearch(){
  var q=SlaveSearch.Query(3,3,1);
  if(BitConverter.ToString(q)!="03-03-00-01-00-01-D4-28")throw new Exception("query");
  foreach(int f in new[]{3,4})foreach(int id in new[]{1,3,247}){
   q=SlaveSearch.Query(id,f,65535);
   var buf=new List<byte>();foreach(byte v in q){buf.Add(v);if(SlaveSearch.Decode(buf,q)!=null)throw new Exception("echo");}
   var good=Wire.Pack((byte)id,(byte)f,2,0,246);
   if(SlaveSearch.Decode(good.ToList(),q)!="RAW 246"||SlaveSearch.Decode(Wire.Pack((byte)id,(byte)(f|128),2).ToList(),q)!="Исключение 02")throw new Exception("decode");
   good[6]^=1;if(SlaveSearch.Decode(good.ToList(),q)!=null||SlaveSearch.Decode(Wire.Pack(7,(byte)f,2,0,0).ToList(),q)!=null)throw new Exception("invalid");
  }
  using(var f=new SlaveSearch("COM6","9600","8N1")){f.Show();Application.DoEvents();f.Close();}
  using(var a=new ActiveForm(false,Make("COM6",9600,"8N1"),new List<Device>(),feed.profiles)){
   a.Show();Application.DoEvents();if(!a.Controls.OfType<Button>().Any(b=>b.Text=="Поиск слейвов"&&b.Enabled))throw new Exception("button");a.Close();}
  feed.Get(3).name="TEST";feed.Get(3).profile="TH-485";
  ApplySearch(new List<FoundSlave>{new FoundSlave{id=3,baud=9600,fmt="8N1"},new FoundSlave{id=247,baud=9600,fmt="8N1"}});
  if(feed.devices.Count!=2||marked.Count!=2||feed.Get(3).name!="TEST"||feed.Get(3).profile!="TH-485")throw new Exception("merge");
  Clear();Console.WriteLine("PASS search UI, merge, CRC, exception, echo, wrong ID");
 }
}
