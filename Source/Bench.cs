using System;
using System.Linq;
using System.IO;
using System.IO.Ports;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Diagnostics;

class Unit {
 public int id, temp=220,rh=450,di,code,hz,cmd,hits,sent,delay,state=-1;
 public bool online=true,broken,bad;
 public string seen="—";
 public bool th { get {return id<=4||id>=13&&id<=15;} }
 public bool f {get{return id>=16&&id<=18||id>=27;}}
 public bool input {get{return new[]{5,9,16,19,23,27}.Contains(id);}}
 public string model {get{return th?"TH-485-1":f?"Dacond F100":"VFD-1";}}
 public int actual {get{return state>=0?state:broken?(f?1024:4):cmd==1?1:f?0:3;}}
 public int Get(int r){
  if(th)return r==0?rh:r==1?temp&65535:-1;
  if(r==(f?1014:12288))return actual;
  if(r==(f?1060:32768))return code;
  if(input&&r==(f?1069:4104))return di;
  if(r==(f?33057:4096))return hz;
  if(r==(f?33058:8192))return cmd;
  return -1;
 }
 public byte[] Reply(byte[] q){
  if(!online)return null;
  byte a=q[0],fn=q[1];
  int r=q[2]*256+q[3],v=q[4]*256+q[5];
  if(fn==6){
   if(!th&&r==(f?33057:4096))hz=v;
   else if(!th&&r==(f?33058:8192))cmd=v;
   else return Wire.Pack(a,134,2);
   return (byte[])q.Clone();
  }
  if(fn!=3)return Wire.Pack(a,(byte)(fn|128),1);
  if(v<1||v>125)return Wire.Pack(a,131,3);
  var bytes=new List<byte>{a,3,(byte)(2*v)};
  for(int j=0;j<v;j++){
   int value=Get(r+j);
   if(value<0)return Wire.Pack(a,131,2);
   bytes.Add((byte)(value>>8));bytes.Add((byte)value);
  }
  return Wire.Pack(bytes.ToArray());
 }
}
class Bench:Form {
 Unit[] units=Enumerable.Range(0,30).Select(a=>new Unit{id=a}).ToArray();
 DataGridView g=new DataGridView();
 ComboBox port=new ComboBox(),rate=new ComboBox(),format=new ComboBox(),filter=new ComboBox();
 Button run;
 Label stats=new Label(),details=new Label();
 RichTextBox log=new RichTextBox();
 System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 ConcurrentQueue<string> lines=new ConcurrentQueue<string>();
 volatile bool live;
 volatile string failure;
 int received,answered;
 Thread worker;
 Color navy=Color.FromArgb(22,42,63),green=Color.FromArgb(0,115,108);
 void Add(Control c,int x,int y,int width,int h){c.SetBounds(x,y,width,h);Controls.Add(c);}
 void Combo(ComboBox c,int x,int width,params string[] items){
  c.DropDownStyle=ComboBoxStyle.DropDownList;Add(c,x,15,width,28);c.Items.AddRange(items);if(items.Length>0)c.SelectedIndex=0;
 }
 Button ButtonAt(string text,int x,int y,int width,Action action){
  Button b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=navy};
  b.FlatAppearance.BorderColor=Color.LightSteelBlue;
  b.Click+=delegate{try{action();}catch(Exception e){MessageBox.Show(e.Message);}};Add(b,x,y,width,32);return b;
 }
 void RefreshPorts(){
  if(worker!=null)return;
  port.Items.Clear();port.Items.AddRange(SerialPort.GetPortNames());
  if(port.Items.Count>0)port.SelectedIndex=port.Items.Contains("COM6")?port.Items.IndexOf("COM6"):0;
 }
 public Bench(){
  Text="BusLab 0.4.3   /   Стенд вентиляции    •    R3.6    /    Modbus RTU Slave";
  Font=new Font("Segoe UI",9);BackColor=Color.FromArgb(240,245,248);ForeColor=navy;
  StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(1000,640);
  ClientSize=new Size(Math.Min(1260,Screen.PrimaryScreen.WorkingArea.Width-30),Math.Min(900,Screen.PrimaryScreen.WorkingArea.Height-60));
  int h=ClientSize.Height,w=ClientSize.Width;
  foreach(var unit in units)unit.delay=unit.th?50:10;
  Combo(port,14,96);RefreshPorts();ButtonAt("Обновить",116,11,88,RefreshPorts);
  Combo(rate,216,90,"9600","4800","19200","38400","57600","115200");
  Combo(format,314,76,"8N1","8E1","8O1","8N2");
  run=ButtonAt("Запустить стенд",400,11,152,Toggle);run.BackColor=green;run.ForeColor=Color.White;
  Add(stats,567,18,w-580,25);stats.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
  Combo(filter,14,170,"Все 28 устройств","Температура и RH","VFD-1","Dacond F100","Входы DI","Нет связи");
  filter.SetBounds(14,57,170,28);
  ButtonAt("Все на связи",195,53,123,delegate{All(u=>u.online=true);}).TabStop=false;
  ButtonAt("Сброс сбоев",327,53,120,delegate{All(u=>{u.online=true;u.broken=u.bad=false;u.code=u.di=0;u.delay=u.th?50:10;u.state=-1;});});
  ButtonAt("Самопроверка",455,53,135,delegate{MessageBox.Show(Check(),"Vent485");});
  ButtonAt("Сохранить лог",599,53,132,Save);
  ButtonAt("Очистить лог",740,53,126,delegate{log.Clear();});
  Add(g,14,96,w-28,h-321);g.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
  g.BackgroundColor=Color.White;g.BorderStyle=BorderStyle.None;g.AllowUserToAddRows=g.AllowUserToDeleteRows=g.AllowUserToResizeRows=false;
  g.RowHeadersVisible=false;g.MultiSelect=false;g.SelectionMode=DataGridViewSelectionMode.CellSelect;
  g.EnableHeadersVisualStyles=false;g.ColumnHeadersDefaultCellStyle.BackColor=navy;g.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
  g.ColumnHeadersHeight=34;g.RowTemplate.Height=27;g.GridColor=Color.FromArgb(222,230,236);
  g.DefaultCellStyle.SelectionBackColor=green;g.DefaultCellStyle.SelectionForeColor=Color.White;
  string[] labels={"ID","Модель","Связь","T °C","RH %","DI","Авария","Код","Статус¹","Факт","Задание","Команда","мс","CRC ×","RX / TX","Запрос"};
  int[] widths={38,115,55,58,55,56,66,58,65,55,75,92,69,58,85,95};
  for(int j=0;j<labels.Length;j++){
   DataGridViewColumn col=j==2||j==6||j==13?(DataGridViewColumn)new DataGridViewCheckBoxColumn():new DataGridViewTextBoxColumn();
   col.HeaderText=labels[j];col.Width=widths[j];col.SortMode=DataGridViewColumnSortMode.NotSortable;
   col.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;g.Columns.Add(col);
  }
  g.Columns[12].ToolTipText="Задержка ответа ID, 0–5000 мс. Enter применяет к следующему запросу.";g.Columns[8].ToolTipText="Принудительное состояние ПЧ, пусто = авто. Приоритет выше галочки аварии.";
  g.Columns[13].ToolTipText="Испортить CRC ответа";
  for(int a=2;a<=29;a++){
   Unit u=units[a];int i=g.Rows.Add();var row=g.Rows[i];row.Tag=u;
   row.Cells[0].Value=a;row.Cells[1].Value=u.model;
   for(int j=0;j<16;j++){
    bool edit=j==2||j==12||j==13||(u.th?(j==3||j==4):(j==5&&u.input||j>=6&&j<=8));
    row.Cells[j].ReadOnly=!edit;row.Cells[j].Style.BackColor=edit?Color.White:Color.FromArgb(235,241,246);
   }
   if(u.th)row.Cells[6].Value=false;
   Sync(i);
  }
  g.Columns[0].Frozen=g.Columns[1].Frozen=true;
  g.CurrentCellDirtyStateChanged+=delegate{if(g.IsCurrentCellDirty&&g.CurrentCell is DataGridViewCheckBoxCell)g.CommitEdit(DataGridViewDataErrorContexts.Commit);};
  g.CellValueChanged+=Changed;g.CellEndEdit+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0)Sync(e.RowIndex);};
  filter.SelectedIndexChanged+=delegate{Filter();};
  Add(details,14,h-219,w-28,49);details.Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
  Add(log,14,h-166,w-28,153);log.Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
  log.BackColor=navy;log.ForeColor=Color.Aquamarine;log.ReadOnly=true;log.Font=new Font("Consolas",9);log.BorderStyle=BorderStyle.None;
  log.Text="ПЧ 10 мс • T/RH 50 мс. Стенд остановлен. Белые ячейки можно менять. Работа только на отдельной линии с контроллером.\n";
  timer.Interval=180;timer.Tick+=delegate{PaintData();};timer.Start();PaintData();
  FormClosing+=(sender,e)=>{
   if(worker!=null && e.CloseReason==CloseReason.UserClosing){
    e.Cancel=true;closePending=true;Stop();return;
   }
   live=false;timer.Stop();
  };
  Disposed+=delegate{live=false;timer.Dispose();};
 }
 bool syncing;
 void Sync(int i){
  syncing=true;var cells=g.Rows[i].Cells;Unit u=units[i+2];
  lock(u){
   cells[2].Value=u.online;cells[12].Value=u.delay.ToString();cells[13].Value=u.bad;
   if(u.th){cells[3].Value=(u.temp/10.0).ToString("F1");cells[4].Value=(u.rh/10.0).ToString("F1");}
   else{if(u.input)cells[5].Value=u.di.ToString();cells[6].Value=u.broken;cells[7].Value=u.code.ToString();cells[8].Value=u.state<0?"":u.state.ToString();}
  }
  syncing=false;
 }
 static int Number(string s,int max){
  int n=int.Parse(s);if(n<0||n>max)throw new FormatException();return n;
 }
 void Changed(object sender,DataGridViewCellEventArgs e){
  if(syncing||e.RowIndex<0)return;
  int i=e.RowIndex,j=e.ColumnIndex;if(g.Rows[i].Cells[j].ReadOnly)return;
  Unit u=units[i+2];object v=g.Rows[i].Cells[j].Value;string s=Convert.ToString(v).Trim();
  try{lock(u){
   if(j==2)u.online=Convert.ToBoolean(v);
   if(j==6)u.broken=Convert.ToBoolean(v);
   if(j==13)u.bad=Convert.ToBoolean(v);
   if(j==3||j==4){
    int n=checked((int)Math.Round(double.Parse(s.Replace(',','.'),CultureInfo.InvariantCulture)*10));
    if(j==3)u.temp=checked((short)n);else u.rh=Number(n.ToString(),1000);
   }
   if(j==5)u.di=Number(s,65535);
   if(j==7)u.code=Number(s,65535);
   if(j==8)u.state=s==""?-1:Number(s,65535);
   if(j==12)u.delay=Number(s,5000);
  }}catch{MessageBox.Show("Проверьте ввод. RH 0–100%, задержка 0–5000 мс, слова 0–65535. Для автостатуса очистите ячейку.");Sync(i);}
 }
 void All(Action<Unit> act){
  g.EndEdit();for(int i=0;i<28;i++){Unit u=units[i+2];lock(u)act(u);Sync(i);}Filter();
 }
 void Filter(){
  g.CurrentCell=null;int f=filter.SelectedIndex;
  foreach(DataGridViewRow row in g.Rows){Unit u=(Unit)row.Tag;row.Visible=f==0||f==1&&u.th||f==2&&!u.th&&!u.f||f==3&&u.f||f==4&&u.input||f==5&&!u.online;}
  var r=g.Rows.Cast<DataGridViewRow>().FirstOrDefault(x=>x.Visible);if(r!=null)g.CurrentCell=r.Cells[0];
 }
 void PaintData(){
  if(FinishStop())return;
  int active=0;
  foreach(DataGridViewRow row in g.Rows){Unit u=(Unit)row.Tag;var c=row.Cells;
   lock(u){
    if(u.online)active++;
    c[0].Style.ForeColor=!u.online?Color.Gray:u.broken||u.bad?Color.Firebrick:green;
    if(!u.th){c[9].Value=u.actual;c[10].Value=u.hz;c[11].Value=u.cmd==1?"1 • пуск":u.cmd==(u.f?16:6)?u.cmd+" • стоп":u.cmd.ToString();}
    c[14].Value=u.hits+" / "+u.sent;c[15].Value=u.seen;
   }
  }
  stats.Text=(worker==null?"СТОП":live?"РАБОТАЕТ":(warned?"ПОРТ ЗАНЯТ • ":"ОСТАНОВКА • ")+stage)+"    •    включено "+active+"/28    •    RX "+received+"    TX "+answered;
  Unit sel=g.CurrentRow==null?null:(Unit)g.CurrentRow.Tag;
  details.Text=(sel==null?"":("№"+sel.id+"   "+(sel.th?"03    RH ×10 → 0     T ×10 → 1":sel.f?"03    состояние 1014    код 1060"+(sel.input?"    DI 1069":"")+"      /      06    задание 33057    команда 33058":"03    состояние 12288    код 32768"+(sel.input?"    DI 4104":"")+"      /      06    задание 4096    команда 8192")))+
    "\n¹ Статус пустой = авто. Введённое слово важнее аварии. DI = 1 — газ. мс от 0 до 5000. CRC × портит ответ.";
  FlushLog();
 }
 const int LogLimit=180000;
 void FlushLog(){
  string line;
  var batch=new StringBuilder();
  while(batch.Length<16000 && lines.TryDequeue(out line))batch.AppendLine(line);
  if(batch.Length==0)return;
  if(log.TextLength+batch.Length>LogLimit){
   // Replace the whole read-only view on rollover. Never edit a protected selection.
   string text=log.Text+batch.ToString();
   int first=text.IndexOf('\n',Math.Max(0,text.Length-135000));
   log.Text=first<0?text.Substring(Math.Max(0,text.Length-135000)):text.Substring(first+1);
  }else log.AppendText(batch.ToString());
  log.Select(log.TextLength,0);
  log.ScrollToCaret();
 }
 void Save(){
  using(var d=new SaveFileDialog{Filter="TXT|*.txt",FileName="Bench485_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt"})
   if(d.ShowDialog()==DialogResult.OK)File.WriteAllText(d.FileName,log.Text,Encoding.UTF8);
 }
 void Print(string text){if(lines.Count<2000)lines.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff")+"  "+text);}
 volatile string stage="ожидание";
 string deviceName="";
 bool closePending,warned;
 readonly Stopwatch stopping=new Stopwatch();
 readonly ConcurrentQueue<string> diag=new ConcurrentQueue<string>();
 static readonly int logPid=Process.GetCurrentProcess().Id; int writing;
 void TraceStop(string action){
  diag.Enqueue(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+deviceName+" "+action+" / "+stage);
  ScheduleLog();
 }
 void ScheduleLog(){
  if(Interlocked.Exchange(ref writing,1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Logs");
    Directory.CreateDirectory(folder);
    string entry;
    while(diag.TryDequeue(out entry))File.AppendAllText(Path.Combine(folder,"BenchStop-"+logPid+".log"),entry+Environment.NewLine,Encoding.UTF8);
   }catch(Exception ex){string discard;while(diag.TryDequeue(out discard)){}Print("Ошибка диагностики: "+ex.Message);}
   finally{Interlocked.Exchange(ref writing,0);if(!diag.IsEmpty)ScheduleLog();}
  });
 }
 void Stop(){
  if(worker==null||stopping.IsRunning)return;
  stopping.Restart();live=false;warned=false;
  run.Enabled=false;run.Text="Остановка…";
  TraceStop("STOP");Print("Остановка "+deviceName+" • "+stage);
 }
 bool FinishStop(){
  if(worker==null)return false;
  if(worker.IsAlive){
   if(stopping.IsRunning&&!warned&&stopping.ElapsedMilliseconds>=2000){
    warned=true;run.Text="Жду порт…";TraceStop("TIMEOUT");
    Print("Более 2 с • "+deviceName+" • "+stage+". Повторный запуск заблокирован до выхода потока.");
   }
   return false;
  }
  worker=null;live=false;stopping.Stop();
  string msg=failure??("Остановлено • "+deviceName+" • "+stopping.ElapsedMilliseconds+" мс до проверки");
  TraceStop(msg);Print(msg);failure=null;warned=false;
  run.Enabled=port.Enabled=rate.Enabled=format.Enabled=true;run.Text="Запустить стенд";run.BackColor=green;
  if(closePending){closePending=false;timer.Stop();Close();return true;}
  return false;
 }
 void Toggle(){
  if(live){Stop();return;}
  if(worker!=null)return;
  if(port.Text==""){MessageBox.Show("Выберите COM-порт.");return;}
  if(MessageBox.Show("Только для отдельной стендовой линии. Отключите реальные устройства с адресами 2–29 и исключите запуск реального оборудования контроллером. Запустить ответы на "+port.Text+"?","Стенд",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  string name=port.Text,fmt=format.Text;int baud=int.Parse(rate.Text);
  port.Enabled=rate.Enabled=format.Enabled=false;run.Text="Остановить";run.BackColor=Color.Firebrick;
  deviceName=name;stage="открытие";TraceStop("START");live=true;worker=new Thread(new ThreadStart(delegate{Work(name,baud,fmt);}));worker.IsBackground=true;worker.Start();
 }
 static bool Valid(byte[] b){
  byte[] c=Wire.Pack(b.Take(b.Length-2).ToArray());return b.SequenceEqual(c);
 }
 void Work(string name,int baud,string fmt){
  try{
   var p=new SerialPort(name,baud,fmt=="8E1"?Parity.Even:fmt=="8O1"?Parity.Odd:Parity.None,8,fmt=="8N2"?StopBits.Two:StopBits.One);try{
    p.ReadTimeout=35;p.WriteTimeout=150;p.Open();p.DiscardInBuffer();Print(name+" "+baud+" "+fmt+" • ожидаю запросы ОВЕН");
    int gap=(int)Math.Ceiling(3500.0*(fmt=="8N1"?10:11)/baud);var buf=new List<byte>();var sw=Stopwatch.StartNew();long last=0;
    while(live){
     stage="чтение";int c;try{c=p.ReadByte();if(!live)break;}catch(TimeoutException){buf.Clear();continue;}
     if(sw.ElapsedMilliseconds-last>40)buf.Clear();last=sw.ElapsedMilliseconds;
     buf.Add((byte)c);if(buf.Count<8)continue;
     byte[] q=buf.ToArray();
     if(!Valid(q)){buf.RemoveAt(0);continue;}
     buf.Clear();int a=q[0];if(a<2||a>29||!(q[1]==3||q[1]==6||q[1]==4))continue;
     Unit u=units[a];int delay;bool bad;byte[] reply;
     lock(u){u.hits++;u.seen=DateTime.Now.ToString("HH:mm:ss");reply=u.Reply(q);bad=u.bad;delay=u.delay;}
     received++;Print("RX   "+Wire.Hex(q)+"    №"+a+"  R"+(q[2]*256+q[3])+(reply==null?"  • отключено":""));
     if(reply==null)continue;
     if(bad)reply[reply.Length-1]^=1;
     stage="задержка";var waiting=Stopwatch.StartNew();
     if(!ReplyDelay.Wait(gap,delay,()=>live,()=>p.BytesToRead>0)){
      if(!live)break;
      Print("ID "+a+" • отмена ответа после "+waiting.ElapsedMilliseconds+" мс, новые данные на линии");continue;}
     if(!live)break;
     if(p.BytesToRead>0){Print("Шина занята, ответ пропущен");continue;}
     stage="передача";p.Write(reply,0,reply.Length);answered++;lock(u)u.sent++;
     Print("TX   "+Wire.Hex(reply)+"   ID "+a+"   "+delay+" мс / ожидание ПК "+waiting.ElapsedMilliseconds+" мс"+(bad?"    CRC ×":reply[1]>127?"    исключение":""));
    }
   }finally{
    stage="закрытие";TraceStop("DISPOSE");p.Dispose();stage="закрыт";TraceStop("CLOSED");
   }
  }catch(Exception e){failure="Ошибка порта: "+e.Message;TraceStop(e.ToString());}
 }
 static void Assert(bool ok){if(!ok)throw new Exception("Ошибка проверки стенда");}
 static byte[] Q(int a,int fn,int r,int v){return Wire.Pack((byte)a,(byte)fn,(byte)(r>>8),(byte)r,(byte)(v>>8),(byte)v);}
 public static string Check(){
  int count=0;
  for(int a=2;a<=29;a++){
   Unit u=new Unit{id=a};
   if(u.th){
    u.temp=-350;u.rh=456;
    Assert(u.Reply(Q(a,3,0,2)).SequenceEqual(Wire.Pack((byte)a,3,4,1,200,254,162)));count+=2;
   }else{
    int r=u.f?33058:8192;
    foreach(int val in new[]{1,u.f?16:6}){byte[] q=Q(a,6,r,val);Assert(q.SequenceEqual(u.Reply(q))&&u.cmd==val);}
    u.broken=true;u.code=37;
    Assert(u.Get(u.f?1014:12288)==(u.f?1024:4)&&u.Get(u.f?1060:32768)==37);count+=4;
    if(u.input){u.di=1;Assert(u.Get(u.f?1069:4104)==1);count++;}
   }
   Assert(u.Reply(Q(a,3,65535,1))[1]==131);u.online=false;Assert(u.Reply(Q(a,3,1,1))==null);
  }
  Assert(count==106);return "28 устройств • 106 переменных. Проверка модели пройдена. COM-порт не использовался.";
 }
 public static void Verify(){
  Console.WriteLine(Check());int n=0;
  foreach(string line in File.ReadAllLines("Map.csv").Skip(1)){
   var t=line.Split(';');Unit u=new Unit{id=int.Parse(t[0])};int f=int.Parse(t[3]),r=int.Parse(t[4]);
   byte[] q=Q(u.id,f,r,f==3?1:321);byte[] res=u.Reply(q);
   Assert(Valid(res)&&res[1]==f&&res[0]==u.id&&(f==3?res.Length==7:res.SequenceEqual(q)&&u.Get(r)==321));n++;
  }
  Assert(n==106);
  using(Bench b=new Bench()){
   b.g.DataError+=(sender,e)=>{throw e.Exception;};b.Show();Application.DoEvents();Assert(b.g.Rows.Count==28);for(int a=2;a<=29;a++){int ms=(a<=4||a>=13&&a<=15)?50:10;Assert(b.units[a].delay==ms&&Convert.ToInt32(b.g.Rows[a-2].Cells[12].Value)==ms);}Console.WriteLine("28 delays OK");
   for(int i=0;i<6;i++){b.filter.SelectedIndex=i;b.PaintData();}
   b.filter.SelectedIndex=0;b.g.Rows[0].Cells[3].Value="-32,5";Assert(b.units[2].temp==-325);
   b.g.Rows[3].Cells[6].Value=true;Assert(b.units[5].actual==4);
   foreach(int delay in new[]{0,200,240,250,300,5000}){b.g.Rows[1].Cells[12].Value=delay.ToString();Assert(b.units[3].delay==delay&&b.units[2].delay==50);}
   b.timer.Stop();
   b.log.Clear();
   for(int j=0;j<1700;j++)b.lines.Enqueue("entry"+j+" "+new string('X',300));
   b.FlushLog();
   Assert(b.lines.Count>0);
   b.FlushLog();
   Assert(b.log.Text.Contains("entry52 ") && b.log.Text.Contains("entry53 "));
   int rolls=0;
   while(!b.lines.IsEmpty){
    int before=b.log.TextLength;
    b.FlushLog();
    if(b.log.TextLength<before)rolls++;
    Assert(b.log.ReadOnly && b.log.TextLength<=LogLimit);
   }
   string[] kept=b.log.Text.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
   Assert(rolls>=6 && kept.Length>400);
   for(int j=0;j<kept.Length;j++)Assert(kept[j].StartsWith("entry"+(1700-kept.Length+j)+" "));
   b.log.Clear();Assert(b.log.TextLength==0);
   Console.WriteLine("Log rollovers "+rolls+", continuous tail "+kept.Length+" OK");
   b.deviceName="TEST";b.stage="закрытие";
   using(var gate=new ManualResetEvent(false)){
    b.live=true;b.worker=new Thread(()=>{gate.WaitOne(6000);});b.worker.IsBackground=true;b.worker.Start();
    var watch=Stopwatch.StartNew();b.Toggle();Assert(watch.ElapsedMilliseconds<500&&!b.live&&!b.run.Enabled);
    bool responsive=false;b.BeginInvoke((Action)(()=>responsive=true));
    while(watch.ElapsedMilliseconds<2110){Application.DoEvents();Thread.Sleep(10);}
    b.PaintData();Assert(responsive&&b.warned&&!b.run.Enabled);
    gate.Set();Assert(b.worker.Join(1000));b.PaintData();Assert(b.worker==null&&b.run.Enabled);
   }
   for(int j=0;j<10;j++){
    b.live=true;b.worker=new Thread(()=>{while(b.live)Thread.Sleep(1);});b.worker.IsBackground=true;b.worker.Start();
    b.Stop();Assert(b.worker.Join(1000));b.PaintData();Assert(b.run.Enabled&&b.worker==null);
   }
   Console.WriteLine("PASS STOP UI / delayed close / 10 cycles");
   b.Close();
  }
  Console.WriteLine("PASS MAP + UI");
 }
}
