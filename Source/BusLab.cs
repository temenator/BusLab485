using System.Runtime.InteropServices;
using System;
using System.IO;
using System.IO.Ports;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Threading;
using System.Globalization;
using System.Collections.Concurrent;

class Reg{
 public int fc,r,delay=-1; public string type,unit,name;public double scale;
 public string Show(int v){
 if(type=="WORD")return ActiveForm.Word(v);
 if(type=="RAW")return v+" RAW";
 if(type=="VER")return (v>>8)+"."+(v&255).ToString("00");
 if(type=="BITS")return Convert.ToString(v,2).PadLeft(16,'0');
 return ((type=="I16"?(short)v:v)*scale).ToString("0.####")+" "+unit;
 }
 public static Reg Parse(string line){
 string[] p=line.Split(';');Reg x=new Reg{fc=int.Parse(p[0]),r=ushort.Parse(p[1]),type=p[2],scale=double.Parse(p[3].Replace(',','.'),CultureInfo.InvariantCulture),unit=p[4],name=p[5]};
 if((x.fc!=3&&x.fc!=4&&x.fc!=6)||!new[]{"U16","I16","BITS","VER"}.Contains(x.type)||! (x.scale>0&&x.scale<1e10))throw new FormatException(line);
 return x;}
}
class Device{
 public int probeFc=3,probeReg; public int? probeValue;
 public int id,q,a,exceptions;public string profile="",name="",last=""; public long seen;
 public SortedSet<int> regs=new SortedSet<int>(),fc=new SortedSet<int>();
 public Dictionary<int,int> values=new Dictionary<int,int>();
 public Packet latest;
}
class Packet{
 public long ms;public string time,hex,kind,info="";public int id,fc,r=-1,n;public int[] vals;
 public bool err;
}
class Feed{
 public SortedDictionary<int,Device> devices=new SortedDictionary<int,Device>();
 public Queue<Packet> history=new Queue<Packet>();public Packet pending;public int raw,total,answers,timeout=200;
 public Dictionary<string,List<Reg>> profiles=new Dictionary<string,List<Reg>>();
 public Device Get(int id){if(!devices.ContainsKey(id))devices[id]=new Device{id=id};return devices[id];}
 public void Add(Packet t){history.Enqueue(t);if(history.Count>20000)history.Dequeue();}
 public void Expire(long ms,bool next){
  if(pending!=null&&(next||ms-pending.ms>timeout)){
   Add(new Packet{time=pending.time,ms=pending.ms,id=pending.id,fc=pending.fc,r=pending.r,kind="?",info=next?"До следующего запроса нет пары":"Нет пары за "+timeout+" мс",err=true,hex="—"});pending=null;
  }
 }
 public string Decode(Packet t){
  if(t.info!="")return t.info;
  Device d=devices[t.id];List<Reg> lib;profiles.TryGetValue(d.profile,out lib);
  List<string> show=new List<string>();
  for(int j=0;j<Math.Min(t.n,5);j++){
   int r=t.r+j;Reg p=lib==null?null:lib.Find(x=>x.r==r&&x.fc==t.fc);
   string name=p==null?"R"+r:p.name;
   if(t.vals!=null)name+=" = "+(p==null?t.vals[j]+" / "+ActiveForm.Word(t.vals[j]):p.Show(t.vals[j]));
   show.Add(name);
  }
  return String.Join("  •  ",show)+(t.n>5?" …":"");
 }
 public void Frame(byte[] b,bool ok,long ms,string stamp){
  Packet t=new Packet{time=stamp,ms=ms,hex=Wire.Hex(b),kind="RAW"};
  if(!ok){t.info="Фрагмент / неизвестный формат / CRC";raw++;t.err=true;Add(t);return;}
  total++;int id=b[0],f=b[1];
  if(id==253){t.info="FD • "+(b[3]==2?"4800":b[3]==3?"9600":"код "+b[3])+" • поле ID "+b[4];Add(t);return;}
  t.id=id;t.fc=f&127;Device d=Get(id);d.fc.Add(t.fc);d.seen=ms;d.last=stamp;
  Expire(ms,false);
  bool match=pending!=null&&pending.id==id&&pending.fc==t.fc;
  if(f>127){
   t.err=true;t.kind="EX";t.info="Исключение "+b[2];d.exceptions++;
   if(match){t.r=pending.r;pending=null;d.a++;answers++;}
  }else if((f==3||f==4)&&b.Length!=8){
   t.kind="ОТВ";
   if(match&&b[2]==pending.n*2){
    t.r=pending.r;t.n=pending.n;t.vals=new int[t.n];
    for(int j=0;j<t.n;j++)d.values[f*65536+t.r+j]=t.vals[j]=b[3+j*2]*256+b[4+j*2];
    d.a++;answers++;pending=null;
   }else t.info="Ответ без сопоставленного запроса";
  }else{
   t.r=b[2]*256+b[3];int v=b[4]*256+b[5];t.n=f==6?1:v;
   if(f==6)t.vals=new[]{v};
   if(f==16)t.info="Запись R"+t.r+" × "+v;
   bool echo=match&&pending.r==t.r&&((f==6&&pending.hex==t.hex)||(f==16&&b.Length==8&&pending.n==v));
   if(echo){d.a++;answers++;pending=null;t.kind="ЭХО";}
   else if(f==16&&b.Length==8){t.kind="ОТВ";t.info+=" • без пары";}
   else if(t.n<1||t.n>125||t.r+t.n>65536){t.err=true;t.info="Некорректный диапазон";}
   else{
    Expire(ms,true);t.kind=f==6||f==16?"ЗАП":"ЗПР";pending=t;d.q++;
    for(int j=0;j<t.n;j++)d.regs.Add(t.r+j);
   }
  }
  d.latest=t;Add(t);
 }
}
class Grid:DataGridView{public Grid(){DoubleBuffered=true;}}
partial class BusLab:Form {
 static string root=AppDomain.CurrentDomain.BaseDirectory;
 Feed feed=new Feed(); Wire wire=new Wire();SerialPort port;
 ComboBox ports=new ComboBox(),speed=new ComboBox(),fmt=new ComboBox(),models=new ComboBox(),view=new ComboBox();
 Grid grid=new Grid(),events=new Grid();Label state=new Label(),summary=new Label(),note=new Label();
 Button listen,record,hold;TextBox alias=new TextBox();
 System.Windows.Forms.Timer ui=new System.Windows.Forms.Timer();
 Color bg=Color.FromArgb(16,23,33),card=Color.FromArgb(26,38,53),tone=Color.FromArgb(156,178,201),mint=Color.FromArgb(94,224,197),accent=Color.FromArgb(9,120,111);
 bool play,paused,dirty;int counter,selected;long lastByte;Stopwatch clock=Stopwatch.StartNew();
 int lastCount=-1;HashSet<int> marked=new HashSet<int>();StreamWriter writer;
 string now;
 void Put(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
 Label Lab(string text,int x,int y,int w,Color color,float size=10){
 var l=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,ForeColor=color,Font=new Font("Segoe UI",size,size>11?FontStyle.Bold:FontStyle.Regular)};
 Put(l,x,y,w,32);return l;}
 Button Btn(string s,int x,int y,int width,Action a,bool prime=false){
 var b=new Button{Text=s,FlatStyle=FlatStyle.Flat,BackColor=prime?accent:card,ForeColor=Color.White,Cursor=Cursors.Hand};b.FlatAppearance.BorderSize=0;b.Click+=delegate{Try(a);};Put(b,x,y,width,33);return b;}
 void Try(Action a){try{a();}catch(Exception e){MessageBox.Show(e.Message,"BusLab");}}
 void Combo(ComboBox c,int x,int y,int w,params string[] values){
 c.DropDownStyle=ComboBoxStyle.DropDownList;c.BackColor=card;c.ForeColor=Color.White;c.FlatStyle=FlatStyle.Flat;Put(c,x,y,w,30);
 c.Items.AddRange(values);if(values.Length>0)c.SelectedIndex=0;}
 void Table(Grid g,int y,int h,string[] titles,int[] widths,bool tick){
 g.AllowUserToAddRows=g.AllowUserToDeleteRows=g.AllowUserToResizeRows=g.RowHeadersVisible=g.EnableHeadersVisualStyles=g.MultiSelect=false;
 g.BackgroundColor=card;g.GridColor=Color.FromArgb(43,57,73);g.BorderStyle=BorderStyle.None;g.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
 g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(35,50,68);g.ColumnHeadersDefaultCellStyle.ForeColor=tone;
 g.ColumnHeadersHeight=31;g.DefaultCellStyle.BackColor=card;g.DefaultCellStyle.ForeColor=Color.WhiteSmoke;g.DefaultCellStyle.SelectionBackColor=Color.FromArgb(32,73,84);g.DefaultCellStyle.SelectionForeColor=Color.White;
 g.SelectionMode=DataGridViewSelectionMode.FullRowSelect;g.RowTemplate.Height=tick?29:25;g.ReadOnly=true;
 for(int i=0;i<titles.Length;i++){DataGridViewColumn col=new DataGridViewTextBoxColumn();col.HeaderText=titles[i];col.Width=widths[i];col.SortMode=DataGridViewColumnSortMode.NotSortable;g.Columns.Add(col);}
 g.Columns[titles.Length-1].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;g.Columns[titles.Length-1].MinimumWidth=150;
 Put(g,16,y,1148,h);g.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;}
 public BusLab(){
 Text="BusLab 485   /   0.4.3    •    Windows";BackColor=bg;ForeColor=Color.White;
 Font=new Font("Segoe UI",9.5f);StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(1180,730);MinimumSize=new Size(1160,640);
 Lab("BusLab  485",16,10,157,mint,17);Lab("СНИФФЕР",185,13,99,Color.White);
 Btn("Проект",302,12,89,Project);Btn("Профили",398,12,99,Library);
 Btn("Опрос",504,12,84,Master);Btn("Эмуляция",595,12,107,Slave);
 Btn("TH-485",709,12,91,delegate{Legacy(false);});Btn("Стенд ОВЕН",807,12,119,delegate{Legacy(true);});
 Btn("Импорт",934,12,89,ImportMenu,true);Btn("Справка",1031,12,109,HelpBox);
 Combo(ports,16,65,107);RefreshPorts();Btn("↻",129,60,37,RefreshPorts);
 Combo(speed,174,65,95,"9600","4800","19200","38400","57600","115200","2400","1200");
 Combo(fmt,277,65,72,"8N1","8E1","8O1","8N2");listen=Btn("Слушать",358,60,117,Listen,true);
 record=Btn("●  Запись",484,60,124,Record);Btn("Открыть лог",617,60,119,Replay);Btn("Сброс",745,60,81,Reset);
 state=Lab("",841,60,320,mint);
 summary=Lab("",16,104,1138,Color.White,12);
 Table(grid,146,239,new[]{"Все","ID","Связь","Профиль","Название","FC","Регистры","Запр / отв","Время","Последний пакет"},new[]{44,42,105,135,140,65,132,89,103,180},true);
 grid.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
 if(e.RowIndex<0){if(e.ColumnIndex==0){if(marked.Count==grid.Rows.Count)marked.Clear();else foreach(var a in feed.devices.Keys)marked.Add(a);dirty=true;}return;}
 int a0=(int)grid.Rows[e.RowIndex].Tag;SelectId(a0);
 if(e.ColumnIndex==0){if(!marked.Add(a0))marked.Remove(a0);dirty=true;}
 if(e.ColumnIndex==3)models.DroppedDown=true;};
 grid.KeyUp+=delegate{if(grid.CurrentRow!=null)SelectId((int)grid.CurrentRow.Tag);};
 grid.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0)Details((int)grid.Rows[e.RowIndex].Tag);};
 Combo(models,16,401,182);Btn("Назначить",205,396,112,Assign,true);
 alias.BackColor=card;alias.ForeColor=Color.White;Put(alias,329,401,172,28);
 Btn("Имя строки",509,396,119,delegate{if(selected!=0)feed.Get(selected).name=alias.Text.Trim();dirty=true;});
 Btn("Регистры",636,396,106,delegate{Details(selected);});
 Btn("Снимок CSV",750,396,120,Snapshot);
 Lab("Отметки слева  •  профиль вручную",883,396,281,tone,9);
 Lab("ОБМЕН",16,442,89,tone);Combo(view,108,447,183,"Все пакеты","Текущий ID","Ошибки и RAW","Запись 06 / 16");
 view.SelectedIndexChanged+=delegate{dirty=true;};hold=Btn("Пауза экрана",304,442,135,delegate{paused=!paused;hold.Text=paused?"Продолжить":"Пауза экрана";dirty=true;});
 Lab("Окно пары, мс",455,442,115,tone,9);
 var win=new NumericUpDown{Minimum=20,Maximum=10000,Increment=50,Value=500};feed.timeout=500;Put(win,573,446,86,28);
 win.ValueChanged+=delegate{feed.timeout=(int)win.Value;};
 Lab("Только анализ журнала  •  двойной щелчок открывает HEX",673,442,458,tone,9);
 Table(events,486,205,new[]{"Время","Вид","ID","FC","HEX  /  CRC включён","Расшифровка"},new[]{110,67,45,45,411,310},false);
 events.Anchor|=AnchorStyles.Bottom;events.DefaultCellStyle.Font=new Font("Consolas",9.5f);
 events.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0)MessageBox.Show(Convert.ToString(events.Rows[e.RowIndex].Cells[4].Value),"HEX");};
 note=Lab("Импорт → библиотека ОВЕН, шаблон или проект. Для пассивного наблюдения нажмите «Слушать».",16,693,1145,tone,9);note.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
 LoadLib();wire.Got=delegate(byte[] b,bool ok){feed.Frame(b,ok,clock.ElapsedMilliseconds,now);dirty=true;};
 ui.Interval=35;ui.Tick+=delegate{try{Pump();}catch(Exception ex){Stop();note.Text="Сбой: "+ex.Message;}};ui.Start();
 FormClosing+=delegate{ui.Stop();Stop();};PaintAll();
 }
 void RefreshPorts(){if(port!=null)return;ports.Items.Clear();ports.Items.AddRange(SerialPort.GetPortNames());if(ports.Items.Count>0)ports.SelectedIndex=ports.Items.Contains("COM6")?ports.Items.IndexOf("COM6"):0;}
 void LoadLib(){
 var all=new Dictionary<string,List<Reg>>();string dir=Path.Combine(root,"Profiles");Directory.CreateDirectory(dir);
 foreach(string path in Directory.GetFiles(dir,"*.csv")){
 try{var lib=File.ReadAllLines(path,Encoding.UTF8).Skip(1).Where(x=>x.Trim()!="").Select(Reg.Parse).ToList();
 if(lib.Count==0||lib.GroupBy(x=>x.fc*65536+x.r).Any(x=>x.Count()>1))throw new Exception("Пустой профиль или дубль регистра");
 all.Add(Path.GetFileNameWithoutExtension(path),lib);}
 catch(Exception e){MessageBox.Show(Path.GetFileName(path)+" • "+e.Message);}
 }
 foreach(string path in Directory.GetFiles(dir,"*.bld.json")){
 try{
  var x=ProfileIO.Read(path).Single();int skip;
  string key=Path.GetFileName(path);key=key.Substring(0,key.Length-9);
  if(key.Contains(";"))throw new Exception("Уберите точку с запятой из имени файла");
  all.Add(key,x.Compile(out skip));
 }catch(Exception e){MessageBox.Show(Path.GetFileName(path)+" • "+e.Message,"Ошибка профиля");}
 }
 models.DropDownWidth=355;
 feed.profiles=all;models.Items.Clear();models.Items.Add("Без профиля");models.Items.AddRange(all.Keys.ToArray());models.SelectedIndex=0;dirty=true;
 }
 void SelectId(int a){selected=a;Device d=feed.Get(a);alias.Text=d.name;models.SelectedIndex=Math.Max(0,models.Items.IndexOf(d.profile));dirty=true;}
 void Assign(){
 if(marked.Count==0&&selected==0)throw new Exception("Выберите строку или отметьте несколько ID");
 foreach(int a in marked.Count==0?new[]{selected}:marked.ToArray())feed.Get(a).profile=models.SelectedIndex>0?models.Text:"";
 marked.Clear();paused=false;hold.Text="Пауза экрана";dirty=true;note.Text="Профиль назначен. История пересчитана. Сохраните проект для следующего запуска.";
 }
 void Stop(){
 play=false;var old=port;port=null;if(old!=null)try{old.Dispose();}catch{}
 wire.Feed(new byte[0],true);feed.pending=null;
 var file=writer;writer=null;if(file!=null)try{file.Dispose();}catch(Exception e){note.Text=e.Message;}
 dirty=true;
 }
 void Reset(){
 if(port!=null||writer!=null)throw new Exception("Сначала остановите приём.");
 if(feed.history.Count>0&&MessageBox.Show("Очистить текущий сеанс и назначения? Сохранённые файлы останутся.","Сброс",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
 Clear();
 }
 void Clear(){Stop();sample=false;feed=new Feed{profiles=feed.profiles,timeout=feed.timeout};grid.Rows.Clear();events.Rows.Clear();wire.buf.Clear();selected=0;marked.Clear();alias.Clear();paused=false;hold.Text="Пауза экрана";lastCount=-1;counter=0;dirty=true;}
 static SerialPort Make(string name,int rate,string fmt){return new SerialPort(name,rate,fmt=="8E1"?Parity.Even:fmt=="8O1"?Parity.Odd:Parity.None,8,fmt=="8N2"?StopBits.Two:StopBits.One){ReadTimeout=50,WriteTimeout=300,DtrEnable=false,RtsEnable=false};}
 bool sample;
 void Listen(){
 if(port!=null){Stop();return;}
 if(sample)throw new Exception("Сначала сбросьте открытый журнал, чтобы не смешать данные.");
 if(ports.Text=="")throw new Exception("Выберите COM-порт");var p=Make(ports.Text,int.Parse(speed.Text),fmt.Text);
 try{p.Open();port=p;}catch{p.Dispose();throw;}
 note.Text="Пассивный приём. Для появления данных на шине нужен работающий мастер.";dirty=true;
 }
 void Record(){
 if(writer!=null){writer.Dispose();writer=null;dirty=true;return;}
 if(port==null)throw new Exception("Сначала нажмите «Слушать».");
 using(var s=new SaveFileDialog{Filter="Запись BusLab|*.bus",FileName="Line_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".bus"}){
 if(s.ShowDialog()!=DialogResult.OK)return;writer=new StreamWriter(s.FileName,false,Encoding.UTF8);writer.AutoFlush=true;
 writer.WriteLine("# BusLab 1 "+ports.Text+" "+speed.Text+" "+fmt.Text);note.Text="Запись в "+s.FileName;dirty=true;}
 }
 long paintTime,demoTime;
 void Pump(){
 long ms=clock.ElapsedMilliseconds;now=DateTime.Now.ToString("HH:mm:ss.fff");
 if(play&&ms-demoTime>=420){demoTime=ms;Generate();}
 if(port!=null){
 if(!port.IsOpen)throw new IOException("Порт отключён");
 int n=Math.Min(4096,port.BytesToRead);
 if(n>0){byte[] b=new byte[n];int count=port.Read(b,0,n);if(count<n)Array.Resize(ref b,count);
 if(writer!=null)writer.WriteLine(ms+";"+now+";"+BitConverter.ToString(b));wire.Feed(b,false);lastByte=ms;}
 else if(ms-lastByte>100&&wire.buf.Count>0)wire.Feed(new byte[0],true);
 }
 if(feed.pending!=null&&ms-feed.pending.ms>feed.timeout){feed.Expire(ms,false);dirty=true;}
 if(ms-paintTime>240&&(dirty||ms-paintTime>1100)){paintTime=ms;PaintAll();}
 }
 void PaintAll(){
 bool on=port!=null;ports.Enabled=fmt.Enabled=speed.Enabled=!on;
 listen.Text=on?"Остановить":"Слушать";record.Text=writer==null?"●  Запись":"■  Завершить";record.BackColor=writer==null?card:Color.Firebrick;

 state.Text=on?"●  ТОЛЬКО ПРИЁМ     /     TX 0":play?"●  ДЕМО   /   порт закрыт":sample?"Журнал   /   порт закрыт":"○  Порт закрыт";
 state.ForeColor=sample?Color.Khaki:mint;
 summary.Text="Адресов  "+feed.devices.Count+"       С ответом  "+feed.devices.Values.Count(x=>x.a>0)+"       Без пары  "+feed.devices.Values.Count(x=>x.q>0&&x.a==0)+"       Кадров  "+feed.total+"       RAW  "+feed.raw+"       Отмечено  "+marked.Count;
 if(lastCount!=feed.devices.Count){grid.Rows.Clear();foreach(Device d in feed.devices.Values)grid.Rows[grid.Rows.Add()].Tag=d.id;lastCount=grid.Rows.Count;
 if(selected==0&&lastCount>0)SelectId((int)grid.Rows[0].Tag);
 foreach(DataGridViewRow r in grid.Rows)if((int)r.Tag==selected)grid.CurrentCell=r.Cells[1];}
 if(!paused){
 foreach(DataGridViewRow row in grid.Rows){
 Device d=feed.devices[(int)row.Tag];bool old=on&&clock.ElapsedMilliseconds-d.seen>30000;
 string status=d.latest==null?"Ожидание":old?"Тишина":d.latest.kind=="EX"?"Исключение":d.a==0?"Без пары":d.q-d.a>1?"Проверить":"На связи";
 row.SetValues(marked.Contains(d.id)?"☑":"☐",d.id,status,d.profile==""?"＋ Выбрать":d.profile,d.name,String.Join(",",d.fc),String.Join(",",d.regs),d.q+" / "+d.a,d.last,d.latest==null?"":feed.Decode(d.latest));
 row.Cells[2].Style.ForeColor=status=="На связи"?mint:Color.Khaki;row.Cells[3].Style.ForeColor=Color.LightSkyBlue;
 }
 if(dirty){
 var packets=feed.history.Reverse().Where(t=>view.SelectedIndex==0||view.SelectedIndex==1&&t.id==selected||view.SelectedIndex==2&&t.err||view.SelectedIndex==3&&(t.fc==6||t.fc==16)).Take(120).ToArray();
 if(events.RowCount!=packets.Length)events.RowCount=packets.Length;
 for(int i=0;i<packets.Length;i++){var t=packets[i];var r=events.Rows[i];
 r.SetValues(t.time,t.kind,t.id==0?"":t.id.ToString(),t.fc==0?"":t.fc.ToString("00"),t.hex,feed.Decode(t));
 r.DefaultCellStyle.ForeColor=t.err?Color.Salmon:t.kind=="ОТВ"?mint:t.kind=="ЗАП"?Color.Khaki:Color.LightSkyBlue;}
 events.ClearSelection();}
 }
 dirty=false;
 }


 static byte[] Query(int a,int f,int r,int v){return Wire.Pack((byte)a,(byte)f,(byte)(r>>8),(byte)r,(byte)(v>>8),(byte)v);}
 void Generate(){
 int a=new[]{2,3,4,5,6,16,27,3}[counter++%8];int r=a<5?1:a<10?12288:1014;
 int val=a==2?65536-185:a<5?245+(counter+1)%2:1;
 long ms=clock.ElapsedMilliseconds;DateTime dt=DateTime.Now;
 feed.Frame(Query(a,3,r,1),true,ms,dt.ToString("HH:mm:ss.fff"));
 if(a!=27)feed.Frame(Wire.Pack((byte)a,3,2,(byte)(val>>8),(byte)val),true,ms+18,dt.AddMilliseconds(18).ToString("HH:mm:ss.fff"));
 dirty=true;
 }
 void Demo(){
 if(play){Stop();return;}if(port!=null||(!sample&&feed.devices.Count>0))throw new Exception("Сохраните проект и выполните сброс перед демо.");
 Clear();sample=play=true;for(int i=0;i<7;i++)Generate();note.Text="ДЕМО   •   Отметьте 2, 3, 4 → TH-485 → Назначить. Дважды нажмите строку для деталей.";
 }
 void Replay(){
 if(port!=null)throw new Exception("Остановите приём.");
 using(var d=new OpenFileDialog{Filter="Лог BusLab|*.bus"}){if(d.ShowDialog()!=DialogResult.OK)return;
 ReadLog(d.FileName);}}
 void ReadLog(string path){
 if(new FileInfo(path).Length>32000000)throw new Exception("Просмотр до 32 МБ за раз. Разделите лог по строкам.");
 var f=new Feed{profiles=feed.profiles,timeout=feed.timeout};foreach(Device x in feed.devices.Values){Device y=f.Get(x.id);y.name=x.name;y.profile=x.profile;}
 long m=0;string time="";Wire reader=new Wire();reader.Got=(b,ok)=>f.Frame(b,ok,m,time);
 foreach(var l in File.ReadLines(path)){
 if(l.StartsWith("#")||l.Length==0)continue;var parts=l.Split(';');long stamp=long.Parse(parts[0]);
 if(stamp-m>100)reader.Feed(new byte[0],true);m=stamp;time=parts[1];reader.Feed(parts[2].Split('-').Select(x=>Convert.ToByte(x,16)).ToArray(),false);}
 reader.Feed(new byte[0],true);f.pending=null;Clear();feed=f;sample=true;note.Text="Журнал   •   "+path;
 }
 void Details(int id){
 if(id==0)throw new Exception("Выберите ID");Device d=feed.Get(id);
 var lines=new List<string>();foreach(var kv in d.values.OrderBy(x=>x.Key)){
 int f=kv.Key/65536,r=kv.Key%65536;lines.Add("FC"+f.ToString("00")+"  R"+r+"    0x"+kv.Value.ToString("X4")+"   "+feed.Decode(new Packet{id=id,fc=f,r=r,n=1,vals=new[]{kv.Value}}));}
 MessageBox.Show("Профиль    "+d.profile+"\nЗапросы / ответы    "+d.q+" / "+d.a+"\nИсключения    "+d.exceptions+"\n\n"+String.Join("\n",lines.Take(22))+(lines.Count>22?"\nВсе значения в снимке CSV":""),"ID "+id+"    "+d.name);
 }
 static string Csv(string s){s=s.Replace(';',',').Replace('\n',' ').Replace('\r',' ');return s.Length>0&&"=+-@".Contains(s[0])?"'"+s:s;}
 void Snapshot(){
 using(var d=new SaveFileDialog{Filter="CSV|*.csv",FileName="BusLab_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".csv"}){if(d.ShowDialog()!=DialogResult.OK)return;
 using(var f=new StreamWriter(d.FileName,false,Encoding.UTF8)){
 f.WriteLine("ID;Имя;Профиль;Запросы;Ответы;Исключения;Время ID;FC;Регистр;RAW;Значение");
 foreach(var x in feed.devices.Values){string prefix=x.id+";"+Csv(x.name)+";"+Csv(x.profile)+";"+x.q+";"+x.a+";"+x.exceptions+";"+x.last;
 if(x.values.Count==0)f.WriteLine(prefix+";;;;");foreach(var kv in x.values){int fc=kv.Key/65536,r=kv.Key%65536;f.WriteLine(prefix+";"+fc+";"+r+";"+kv.Value+";"+Csv(feed.Decode(new Packet{id=x.id,r=r,n=1,fc=fc,vals=new[]{kv.Value}})));}}
 }}}
 void MenuBox(string title,string[] choices,Action<int> fn){
 using(Form f=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,BackColor=bg,ClientSize=new Size(425,choices.Length*46+26),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
 int pick=-1;for(int i=0;i<choices.Length;i++){int ix=i;var b=new Button{Text=choices[i],ForeColor=Color.White,BackColor=card,FlatStyle=FlatStyle.Flat,Font=Font};b.SetBounds(15,15+i*46,395,37);b.Click+=delegate{pick=ix;f.Close();};f.Controls.Add(b);}
 f.ShowDialog(this);if(pick>=0)fn(pick);}
 }
 void Project(){
 MenuBox("Проект",new[]{"Сохранить адреса, имена и профили","Открыть проект","Добавить адрес вручную"},delegate(int i){
 if(i==0){using(var s=new SaveFileDialog{Filter="Проект BusLab|*.blp"})if(s.ShowDialog()==DialogResult.OK)File.WriteAllLines(s.FileName,new[]{"BUSLAB1;"+speed.Text+";"+fmt.Text}.Concat(feed.devices.Values.Select(x=>x.id+";"+x.profile+";"+x.name.Replace(';',','))),Encoding.UTF8);return;}
 if(i==2){
 using(Form f=new Form{Text="Новый адрес",ClientSize=new Size(290,70),StartPosition=FormStartPosition.CenterParent}){
 var n=new NumericUpDown{Minimum=1,Maximum=247,Left=12,Top=19};var ok=new Button{Left=150,Top=15,Height=32,Width=126,Text="Добавить",DialogResult=DialogResult.OK};f.Controls.Add(n);f.Controls.Add(ok);
 if(f.ShowDialog()==DialogResult.OK){var dev=feed.Get((int)n.Value);SelectId(dev.id);dirty=true;}}return;}
 if(port!=null)throw new Exception("Остановите приём.");
 using(var d=new OpenFileDialog{Filter="Проект BusLab|*.blp"})if(d.ShowDialog()==DialogResult.OK){
 var a=File.ReadAllLines(d.FileName);var h=a.First().Split(';');if(h[0]!="BUSLAB1"||!speed.Items.Contains(h[1])||!fmt.Items.Contains(h[2]))throw new Exception("Проверьте заголовок проекта.");
 var tmp=new Feed{profiles=feed.profiles,timeout=feed.timeout};foreach(var l in a.Skip(1)){var ar=l.Split(';');int id=int.Parse(ar[0]);if(id<1||id>247||tmp.devices.ContainsKey(id))throw new Exception("Недопустимый или повторный ID");
 Device x=tmp.Get(id);x.name=ar[2];x.profile=ar[1];}
 if(feed.devices.Count>0&&MessageBox.Show("Заменить текущий сеанс проектом?","Открытие",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
 Clear();feed=tmp;speed.SelectedItem=h[1];fmt.SelectedItem=h[2];note.Text="Проект   •   "+d.FileName;}}
 );
 }
 void Library(){MenuBox("Библиотека профилей",new[]{"Открыть папку Profiles","Перечитать CSV и JSON","Создать шаблон из выбранного ID","Импорт профилей и сети","Паспорт прибора → профиль BusLab"},delegate(int i){
 if(i==0)Process.Start("explorer.exe","\""+Path.Combine(root,"Profiles")+"\"");
 if(i==1)LoadLib();
 if(i==3)ImportMenu();if(i==4)Manual();
 if(i==2){
 if(selected==0)throw new Exception("Сначала выберите адрес");
 var regs=feed.history.Where(p=>p.id==selected&&(p.kind=="ЗПР"||p.kind=="ЗАП")&&p.fc!=16).SelectMany(x=>Enumerable.Range(x.r,x.n).Select(r=>x.fc.ToString("00")+";"+r+";U16;1;;R"+r)).Distinct().ToArray();
 if(regs.Length==0)throw new Exception("Для профиля нужны перехваченные запросы 03, 04 или 06.");
 using(var d=new SaveFileDialog{InitialDirectory=Path.Combine(root,"Profiles"),FileName="Device"+selected+".csv",Filter="Профиль|*.csv"})if(d.ShowDialog()==DialogResult.OK){File.WriteAllLines(d.FileName,new[]{"FC;Register;Type;Scale;Unit;Name"}.Concat(regs),Encoding.UTF8);LoadLib();}
 }
 });}
 void Legacy(bool bench){
 if(port!=null||play)throw new Exception("Сначала остановите приём.");
 using(Form f=bench?(Form)new Bench():new Panel485())f.ShowDialog(this);
 }
 void HelpBox(){MessageBox.Show("Слушать — пассивный приём. TX в этом окне отключён.\nПервая колонка — отметить ID. Заголовок «Все» выделяет группу.\nКлик по профилю → выберите модель → Назначить.\nДвойной щелчок по строке — значения. Время — по ПК.\nЗапись — сохраняет байты с момента нажатия. Пауза замораживает экран.\nПроект сохраняет назначения. Профили — CSV и .bld.json.\nОпрос и Эмуляция требуют отдельной линии и закрытого сниффера.\nTH-485 — прежний конфигуратор. Стенд ОВЕН — 28 адресов R3.6.\n\nПодробности в START_RU.txt.","BusLab 485  /  0.4.3");}
 void Master(){Active(false);}
 void Slave(){Active(true);}
 void Active(bool slave){
 if(port!=null||play)throw new Exception("Сначала остановите приём.");
 if(ports.Text=="")throw new Exception("Выберите COM.");
 var targets=feed.devices.Values.Where(x=>marked.Count==0?(slave||x.id==selected):marked.Contains(x.id)).ToList();
 var list=targets.Where(x=>feed.profiles.ContainsKey(x.profile)).ToList();
 if(slave&&list.Count>0&&!list.Any(d=>feed.profiles[d.profile].Any(r=>slave||r.fc!=6)))throw new Exception("Нет поддерживаемых операций для этого режима. Проверьте функции и размер в JSON.");
 if(slave&&list.Count==0)throw new Exception("Добавьте ID через «Проект» или перехват. Назначьте профиль.");
 using(var f=new ActiveForm(slave,Make(ports.Text,int.Parse(speed.Text),fmt.Text),list,feed.profiles)){
  if(!slave)f.Seed(targets.Where(d=>d.id>=1&&d.id<=247&&(!list.Contains(d)||!feed.profiles[d.profile].Any(r=>r.fc==3||r.fc==4))).ToList());
  f.Scan=owner=>{using(var dlg=new SlaveSearch(ports.Text,speed.Text,fmt.Text)){
   if(dlg.ShowDialog(owner)!=DialogResult.OK)return false;
   ApplySearch(dlg.Chosen);return true;
  }};
  f.ShowDialog(this);
 }
 }
 [STAThread] public static void Main(string[] args){
 Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
 if(args.Contains("--bench")){Application.Run(new Bench());return;}
 using(var app=new BusLab()){
 if(args.Contains("--import-test")){app.TestProfiles();return;}
 if(args.Contains("--test")){app.Test();return;}
 Application.Run(app);}
 }
 void Test(){
 ui.Stop();global::ActiveForm.RawTest();TestSearch();Panel485.Test();Bench.Verify();ReplyDelay.Check();Show();Application.DoEvents();Demo();PaintAll();Application.DoEvents();
 Console.WriteLine(feed.devices.Count+" "+feed.answers+" "+feed.total+" "+counter);if(feed.devices.Count!=7||feed.answers!=6)throw new Exception("demo");
 foreach(int x in new[]{2,3,4})marked.Add(x);models.SelectedItem="TH-485";Assign();
 if(!feed.Decode(feed.Get(2).latest).Contains("18")||feed.Get(3).values[196609]!=246)throw new Exception("decode");
 feed.Get(5).profile=feed.Get(6).profile="VFD-1";feed.Get(16).profile="Dacond F100";
 PaintAll();Application.DoEvents();
 using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save("Preview.png");}
 global::ActiveForm.Test(feed);Clear();ReadLog("Sensor03.bus");PaintAll();models.SelectedItem="TH-485";Assign();PaintAll();
 if(feed.answers!=10||feed.total!=20||feed.raw!=0||feed.Get(3).values[196609]!=245)throw new Exception("replay");
 Console.WriteLine("Replay 10/10 OK");Clear();wire.Feed(Query(5,6,8192,1),false);wire.Feed(Query(5,6,8192,1),false);if(feed.answers!=1||feed.Get(5).q!=1)throw new Exception("FC06");wire.Feed(Query(2,4,0,1),false);wire.Feed(Wire.Pack(2,4,2,1,3),false);if(feed.Get(2).values[262144]!=259)throw new Exception("FC04");wire.Feed(new byte[]{3,3,2,0,246,65,193},true);if(feed.raw!=1)throw new Exception("CRC");Console.WriteLine("FC04 / 06 / bad CRC OK");Close();Console.WriteLine("PASS UI + assignment + emulator");}
}


partial class ActiveForm:Form{
 public Func<Form,bool> Scan;
 static int DefaultMs(string profile){return profile=="TH-485"?50:profile=="VFD-1"||profile=="Dacond F100"?10:0;}
 int[] delays=new int[248];
 void ApplyDelay(int id,int val){
  System.Threading.Interlocked.Exchange(ref delays[id],val);
  foreach(DataGridViewRow row in grid.Rows)if(((Entry)row.Tag).id==id&&Convert.ToString(row.Cells[9].Value)!=val.ToString())row.Cells[9].Value=val.ToString();
 }
 class Entry{public int id;public Reg reg;public volatile int value;public volatile bool use=true;public volatile string status="—";}
 Dictionary<int,Entry> map=new Dictionary<int,Entry>();
 Grid grid=new Grid();SerialPort p;bool slave;volatile bool run;Thread th;Button start;Label msg;volatile string line="Сеанс остановлен";System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer();
 static int Key(int id,int f,int r){return (id*10+f)*65536+r;}
 public ActiveForm(bool sim,SerialPort port,List<Device> list,Dictionary<string,List<Reg>> profiles){
 slave=sim;p=port;Font=new Font("Segoe UI",10);Text=(sim?"Эмуляция регистров":"Опрос • только чтение")+"   /   "+p.PortName+"   /   "+p.BaudRate;
 StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(1010,530);MinimumSize=new Size(820,420);
 start=new Button{Text="Запустить",Left=12,Top=10,Width=135,Height=34};Controls.Add(start);
 if(!sim){
  var find=new Button{Text="Поиск слейвов",Left=155,Top=10,Width=170,Height=34,BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
  Controls.Add(find);
  find.Click+=delegate{
   if(run||th!=null&&th.IsAlive){line="Остановите опрос и дождитесь закрытия порта.";return;}
   if(Scan!=null&&Scan(this))Close();
  };
  if(!list.Any(d=>profiles[d.profile].Any(r=>r.fc==3||r.fc==4))){
   start.Enabled=false;line="Введите ID и регистры, нажмите «Добавить» или найдите устройства через «Поиск слейвов».";
  }
 }
 Controls.Add(new Label{Left=sim?160:337,Top=12,Width=sim?760:445,Height=40,Text=sim?"Задержка мс для всего ID (0–5000). Измените одну строку и нажмите Enter.":"Циклическое чтение FC03 и FC04. Снимите отметки с ненужных регистров."});
 grid.SetBounds(12,sim?55:101,986,sim?416:370);grid.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
 grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.RowHeadersVisible=false;grid.RowTemplate.Height=30;
 grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="Вкл",Width=48});
 int k=0;foreach(string s in new[]{"ID","FC","Регистр","Профиль","Название","RAW","Значение","Обмен"}){
 grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=s,Width=new[]{45,45,78,119,203,80,157,109}[k],ReadOnly=!sim||k!=5,SortMode=DataGridViewColumnSortMode.NotSortable});k++;}
 if(sim){grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="мс",Width=77,SortMode=DataGridViewColumnSortMode.NotSortable,ToolTipText="0–5000 мс для всего адреса"});grid.Columns[9].DisplayIndex=2;}
 Controls.Add(grid);
 foreach(var d in list)foreach(var r in profiles[d.profile]){
 if(!sim&&r.fc==6)continue;
 int v;bool known=d.values.TryGetValue(r.fc*65536+r.r,out v);
 var e=new Entry{id=d.id,reg=r,value=known?v:0};map.Add(Key(d.id,r.fc,r.r),e);
 var i=grid.Rows.Add(true,d.id,r.fc,r.r,d.profile,r.name,sim||known?v.ToString():"—",sim||known?r.Show(v):"—","—");grid.Rows[i].Tag=e;if(sim){delays[d.id]=r.delay<0?DefaultMs(d.profile):r.delay;grid.Rows[i].Cells[9].Value=delays[d.id].ToString();}
 }
 if(!sim)RawControls();
 grid.CurrentCellDirtyStateChanged+=delegate{if(grid.CurrentCell is DataGridViewCheckBoxCell&&grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
 grid.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs ev){
 if(ev.RowIndex<0)return;var row=grid.Rows[ev.RowIndex];Entry e=(Entry)row.Tag;
 if(ev.ColumnIndex==0)e.use=Convert.ToBoolean(row.Cells[0].Value);
 if(sim&&ev.ColumnIndex==6&&row.Cells[6].IsInEditMode){int val;if(int.TryParse(Convert.ToString(row.Cells[6].Value),out val)&&val>=-32768&&val<=65535)e.value=val&65535;else MessageBox.Show("Недопустимое значение RAW");}
 };
 grid.CellValidating+=delegate(object sender,DataGridViewCellValidatingEventArgs ev){
 if(!sim||ev.ColumnIndex!=9||!grid.IsCurrentCellInEditMode)return;
 int delay;if(!int.TryParse(Convert.ToString(ev.FormattedValue),out delay)||delay<0||delay>5000){ev.Cancel=true;line="Допустимо 0–5000 мс. Esc отменяет ввод.";return;}};
 grid.CellEndEdit+=delegate(object snd,DataGridViewCellEventArgs ev){
 if(sim&&ev.ColumnIndex==9){var row=grid.Rows[ev.RowIndex];int delay;int id=((Entry)row.Tag).id;
 if(int.TryParse(Convert.ToString(row.Cells[9].Value),out delay)&&delay>=0&&delay<=5000)ApplyDelay(id,delay);else ApplyDelay(id,delays[id]);return;}
 if(!sim||ev.ColumnIndex!=6)return;
 var rr=grid.Rows[ev.RowIndex];int vv;if(int.TryParse(Convert.ToString(rr.Cells[6].Value),out vv)&&vv>=-32768&&vv<=65535)((Entry)rr.Tag).value=vv&65535;};
 msg=new Label{Left=12,Top=480,Width=885,Height=45,Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right,Text=line};Controls.Add(msg);
 start.Click+=delegate{
 if(run){Halt();return;}if(th!=null&&th.IsAlive)return;
 if(!map.Values.Any(x=>x.use)){MessageBox.Show("Нет отмеченных регистров");return;}
 string ids=String.Join(", ",map.Values.Where(x=>x.use).Select(x=>x.id).Distinct());
 if(MessageBox.Show((sim?"Только на отдельном стенде с отключёнными исполнительными механизмами, без совпадающих физических адресов. Отвечать за ID ":"Проверьте, что на линии нет другого мастера. Начать чтение ID ")+ids+"?","Активный режим",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
 run=true;start.Text="Стоп";th=new Thread(Worker){IsBackground=true};th.Start();};
 tick.Interval=240;tick.Tick+=delegate{if(!run)start.Text="Запустить";msg.Text=line;
 foreach(DataGridViewRow row in grid.Rows){var x=(Entry)row.Tag;if(!sim&&x.status=="—")continue;
 if(!sim&&x.status=="Ожидание"){row.Cells[8].Value="Ожидание";continue;}
 if(!sim&&(x.status=="Нет ответа"||x.status.StartsWith("Ошибка"))){row.Cells[6].Value="—";row.Cells[7].Value="—";if(x.reg.type=="WORD")row.Cells[5].Value="—";row.Cells[8].Value=x.status;continue;}
 if(!row.Cells[6].IsInEditMode)row.Cells[6].Value=x.value.ToString();if(x.reg.type=="WORD")row.Cells[5].Value=Bits(x.value);row.Cells[7].Value=x.reg.Show(x.value);row.Cells[8].Value=x.status;}};tick.Start();
 FormClosing+=delegate{tick.Stop();Halt();if(th==null||!th.IsAlive)p.Dispose();};
 }
 void Halt(){run=false;if(th!=null)th.Join(750);start.Text="Запустить";}
 static bool OK(byte[] b){return Wire.Pack(b.Take(b.Length-2).ToArray()).SequenceEqual(b);}
 byte[] Reply(byte[] b){
 int id=b[0],f=b[1],r=b[2]*256+b[3],n=b[4]*256+b[5];
 if(id==0||id>247||!OK(b)||!(f==3||f==4||f==6))return null;
 if(!map.Values.Any(x=>x.id==id&&x.use))return null;
 if(f!=6&&(n<1||n>125))return Wire.Pack(b[0],(byte)(f|128),3);
 var a=new List<byte>{b[0],b[1],(byte)(2*n)};
 for(int j=0;j<(f==6?1:n);j++){
 Entry e;if(r+j>65535||!map.TryGetValue(Key(id,f,r+j),out e))return Wire.Pack(b[0],(byte)(f|128),2);
 if(!e.use)return null;e.status=DateTime.Now.ToString("HH:mm:ss");
 if(f==6){e.value=n;Entry readBack;if(map.TryGetValue(Key(id,3,r),out readBack))readBack.value=n;return b;}int v=e.value;a.Add((byte)(v>>8));a.Add((byte)v);}
 return Wire.Pack(a.ToArray());}
 void Worker(){
 try{p.Open();p.DiscardInBuffer();int gap=Math.Max(2,(int)Math.Ceiling(38500.0/p.BaudRate));
 line="Открыт "+p.PortName;
 if(slave){
 var buf=new List<byte>();while(run){
 try{buf.Add((byte)p.ReadByte());}catch(TimeoutException){buf.Clear();continue;}
 if(buf.Count<8)continue;byte[] q=buf.ToArray();if(!OK(q)){buf.RemoveAt(0);continue;}buf.Clear();
 var result=Reply(q);if(result==null)continue;int delay=Interlocked.CompareExchange(ref delays[q[0]],0,0);var waiting=Stopwatch.StartNew();
 if(!ReplyDelay.Wait(gap,delay,()=>run,()=>p.BytesToRead>0)){line="ID "+q[0]+" ответ отменён через "+waiting.ElapsedMilliseconds+" мс";continue;}
 if(!run||p.BytesToRead>0)continue;
 p.Write(result,0,result.Length);line="ID "+q[0]+"   "+delay+" мс / ожидание ПК "+waiting.ElapsedMilliseconds+" мс   RX "+Wire.Hex(q)+"   TX "+Wire.Hex(result);}
 }else{
 while(run){
 bool any=false;foreach(var x in map.Values){if(!run)break;if(!x.use)continue;any=true;
 int r=x.reg.r;byte[] q=Wire.Pack((byte)x.id,(byte)x.reg.fc,(byte)(r>>8),(byte)r,0,1);
 p.DiscardInBuffer();p.Write(q,0,8);x.status="Ожидание";var buf=new List<byte>();var sw=Stopwatch.StartNew();
 while(run&&sw.ElapsedMilliseconds<400){
 try{buf.Add((byte)p.ReadByte());}catch(TimeoutException){continue;}
 if(buf.Count==8&&buf.SequenceEqual(q)){buf.Clear();continue;}
 if(buf.Count>=5&&buf[0]==x.id&&buf[1]==(x.reg.fc|128)&&OK(buf.ToArray())){x.status="Ошибка "+buf[2];break;}
 if(buf.Count==7&&buf[0]==x.id&&buf[1]==x.reg.fc&&buf[2]==2&&OK(buf.ToArray())){
 x.value=buf[3]*256+buf[4];x.status=DateTime.Now.ToString("HH:mm:ss");break;}}
 if(x.status=="Ожидание")x.status="Нет ответа";
 line="TX "+Wire.Hex(q)+"    RX "+Wire.Hex(buf.Take(32).ToArray());Thread.Sleep(100);}
 if(!any)Thread.Sleep(100);}
 }
 line="Остановлено";
 }catch(Exception ex){line=ex.Message;}finally{try{p.Close();}catch{}run=false;}
 }
 public static void Test(Feed feed){
 using(var f=new ActiveForm(true,new SerialPort("COM6",9600),feed.devices.Values.Where(d=>d.profile!="").ToList(),feed.profiles)){
 f.Show();Application.DoEvents();
 var testCell=f.grid.Rows.Cast<DataGridViewRow>().First(rr=>(int)rr.Cells[1].Value==3).Cells[9];f.grid.CurrentCell=testCell;f.grid.BeginEdit(true);((TextBox)f.grid.EditingControl).Text="250";f.grid.EndEdit();Application.DoEvents();foreach(DataGridViewRow row in f.grid.Rows){if(Convert.ToInt32(row.Cells[9].Value)!=((int)row.Cells[1].Value==3?250:DefaultMs((string)row.Cells[4].Value)))throw new Exception("delay sync");}
 if(!f.Reply(Wire.Read(3,1)).SequenceEqual(Wire.Pack(3,3,2,0,246)))throw new Exception("sim");
 byte[] cmd=Wire.Pack(5,6,32,0,0,1);if(!f.Reply(cmd).SequenceEqual(cmd)||f.map[Key(5,6,8192)].value!=1)throw new Exception("sim cmd");
 if(f.Reply(Wire.Read(3,12))[1]!=131||f.Reply(Wire.Read(8,1))!=null)throw new Exception("bounds");f.Close();}
 }
}







static class ReplyDelay{
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateWaitableTimerExW(IntPtr a,IntPtr name,uint flags,uint access);
 [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h,ref long due,int period,IntPtr fn,IntPtr arg,bool resume);
 [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint milliseconds);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
 public static bool Wait(int gap,int requested,Func<bool> running,Func<bool> busy){
  Stopwatch watch=Stopwatch.StartNew();
  int target=Math.Max(gap,requested);
  IntPtr h=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002);
  try{while(running()&&!busy()){
   long left=target-watch.ElapsedMilliseconds;
   if(left<=0)return running()&&!busy();
   long due=-Math.Max(1L,Math.Min(50000L,target*10000L-(long)(watch.Elapsed.TotalMilliseconds*10000)));
   if(h==IntPtr.Zero||!SetWaitableTimer(h,ref due,0,IntPtr.Zero,IntPtr.Zero,false)||WaitForSingleObject(h,25)!=0)Thread.Sleep(1);
  }
  return false;}finally{if(h!=IntPtr.Zero)CloseHandle(h);}
 }
 public static void Check(){
  foreach(int d in new[]{0,10,50,200,240,250,300}){
   var w=Stopwatch.StartNew();
   if(!Wait(4,d,()=>true,()=>false)||w.ElapsedMilliseconds<Math.Max(4,d))throw new Exception("early");
   Console.WriteLine("delay "+d+" total "+w.ElapsedMilliseconds);
  }
  var sw=Stopwatch.StartNew();
  if(Wait(4,5000,()=>true,()=>sw.ElapsedMilliseconds>=60)||sw.ElapsedMilliseconds>700)throw new Exception("cancel");
  sw.Restart();
  if(Wait(4,5000,()=>sw.ElapsedMilliseconds<60,()=>false)||sw.ElapsedMilliseconds>700)throw new Exception("stop");
  Console.WriteLine("stop/cancel OK");
 }
}
