using System;
using System.IO;
using System.IO.Ports;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Text;
using System.Linq;

class Wire {
 public static byte[] Pack(params byte[] data){
  int c=65535;
  foreach(byte v in data){c^=v;for(int j=0;j<8;j++) c=(c>>1)^((c&1)!=0?40961:0);}
  return data.Concat(new byte[]{(byte)c,(byte)(c>>8)}).ToArray();
 }
 public static byte[] Read(int id,int reg){return Pack((byte)id,3,0,(byte)reg,0,1);}
 public static byte[] Speed(int b){return Pack(253,253,253,(byte)(b==4800?2:3),0);}
 public static string Hex(byte[] b){return BitConverter.ToString(b).Replace('-',' ');}
 public List<byte> buf=new List<byte>();
 public Action<byte[],bool> Got;
 public void Feed(byte[] bytes,bool flush){
  buf.AddRange(bytes);
  while(buf.Count>0){
   int start=-1,len=0;
   for(int i=0;i+5<=buf.Count && start<0;i++){
    int f=buf[i+1];
    if(buf[i]==0||buf[i]>247){
     if(buf[i]!=253||f!=253||buf[i+2]!=253)continue;
    } else if(f!=3&&f!=4&&f!=131&&f!=132&&f!=6&&f!=16)continue;
    int[] sizes=f==253?new[]{7}:f>127?new[]{5}:f==3||f==4?new[]{8,5+(int)buf[i+2]}:f==16&&i+7<=buf.Count?new[]{8,9+(int)buf[i+6]}:new[]{8};
    foreach(int n in sizes){
     if(i+n>buf.Count||n>256)continue;
     byte[] a=Pack(buf.GetRange(i,n-2).ToArray());
     if(a[n-2]==buf[i+n-2]&&a[n-1]==buf[i+n-1]){start=i;len=n;break;}
    }
   }
   if(start<0&&!flush&&buf.Count<512)break;
   int count=start<0?(flush?buf.Count:buf.Count-256):start>0?start:len;
   byte[] part=buf.GetRange(0,count).ToArray();buf.RemoveRange(0,count);
   Got(part,start==0);
  }
 }
}
class Panel485:Form {
 SerialPort p;
 Wire w=new Wire();
 ComboBox port=new ComboBox(), baud=new ComboBox(),target=new ComboBox();
 NumericUpDown id=new NumericUpDown(),limit=new NumericUpDown();
 ListView list=new ListView();
 RichTextBox log=new RichTextBox();
 Label status=new Label();
 Button link,scan,poll,change,once,refresh;
 Timer timer=new Timer();
 Stopwatch watch=Stopwatch.StartNew();
 long Now{get{return watch.ElapsedMilliseconds;}}
 bool Open{get{return p!=null&&p.IsOpen;}}
 int rate{get{return int.Parse(baud.Text);}}
 int addr{get{return (int)id.Value;}}
 int step,first,idx,found,goal,reqId,reqReg,reqFn,reqCount;
 long deadline,last,reqTime;
 string mode="",stage="";
 bool matched;
 Color ink=Color.FromArgb(25,44,65),teal=Color.FromArgb(0,112,109);
 void Put(Control c,int x,int y,int width,int height){
  c.SetBounds(x,y,width,height);Controls.Add(c);
 }
 void Caption(string s,int x,int y,int width){
  Label l=new Label{Text=s,ForeColor=ink,TextAlign=ContentAlignment.MiddleLeft};Put(l,x,y,width,27);
 }
 Button Btn(string s,int x,int y,int width,Action click,bool accent=false){
  Button b=new Button{Text=s,FlatStyle=FlatStyle.Flat,BackColor=accent?teal:Color.White,ForeColor=accent?Color.White:ink,Cursor=Cursors.Hand};
  b.FlatAppearance.BorderColor=accent?teal:Color.LightSteelBlue;
  b.Click+=delegate{Safe(click);};Put(b,x,y,width,32);return b;
 }
 void Safe(Action action){try{action();}catch(Exception e){ClosePort();Note("Ошибка: "+e.Message);}}
 void Ports(){
  string prev=port.Text;port.Items.Clear();port.Items.AddRange(SerialPort.GetPortNames());
  if(port.Items.Count>0)port.SelectedIndex=port.Items.Contains(prev)?port.Items.IndexOf(prev):port.Items.Contains("COM6")?port.Items.IndexOf("COM6"):0;
 }
 public Panel485(){
  Text="Vent 485   /   Датчики вентиляции";Font=new Font("Segoe UI",10);
  BackColor=Color.FromArgb(240,245,248);StartPosition=FormStartPosition.CenterScreen;
  ClientSize=new Size(1000,660);MinimumSize=new Size(1016,620);
  foreach(ComboBox c in new[]{port,baud,target}) c.DropDownStyle=ComboBoxStyle.DropDownList;
  foreach(ComboBox c in new[]{baud,target}){c.Items.AddRange(new[]{"4800","9600"});c.SelectedIndex=0;}
  target.SelectedIndex=1;
  foreach(NumericUpDown n in new[]{id,limit}){n.Minimum=1;n.Maximum=247;}
  id.Value=3;limit.Value=15;
  Caption("Порт",16,16,48);Put(port,66,17,103,30);
  refresh=Btn("Обновить",175,13,99,Ports);
  Put(baud,286,17,85,30);Caption("8N1",378,16,45);
  link=Btn("Открыть",422,13,115,Toggle,true);
  Put(status,551,15,436,28);status.ForeColor=teal;status.TextAlign=ContentAlignment.MiddleLeft;
  Caption("Адрес",16,62,53);Put(id,71,63,63,30);
  once=Btn("Прочитать",144,59,107,delegate{Begin("once");});
  poll=Btn("Опрос 1 с",258,59,105,delegate{Begin("poll");});
  Caption("Поиск с 1 до",382,62,103);Put(limit,488,63,61,30);
  scan=Btn("Найти на обеих",557,59,153,delegate{Begin("scan");});
  Put(target,735,63,81,30);change=Btn("Сменить скорость",822,59,162,Change);
  Caption("УСТРОЙСТВА     /     двойной щелчок выбирает адрес и скорость",16,106,631);
  Btn("Стенд ОВЕН",655,101,155,delegate{if(Open){MessageBox.Show("Сначала закройте порт в основном окне.");return;}using(var b=new Bench())b.ShowDialog(this);},true);
  Btn("Очистить список",822,101,162,delegate{list.Items.Clear();});
  list.View=View.Details;list.FullRowSelect=true;list.GridLines=false;list.HideSelection=false;
  foreach(string s in new[]{"Адрес","Бод","Температура","Версия","Последний ответ","Данные"})list.Columns.Add(s);
  int k=0;foreach(int a in new[]{85,85,140,100,170,355})list.Columns[k++].Width=a;
  Put(list,16,139,968,161);list.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
  list.DoubleClick+=delegate{Safe(delegate{
   if(mode!=""||list.SelectedItems.Count==0)return;
   ListViewItem r=list.SelectedItems[0];id.Value=int.Parse(r.Text);
   int v=int.Parse(r.SubItems[1].Text);if(Open)SetRate(v);else baud.SelectedItem=v.ToString();
  });};
  Caption("ТЕРМИНАЛ    /    Modbus RTU + FD FD FD    •    HEX",16,316,470);
  Btn("Очистить",714,312,100,delegate{log.Clear();});
  Btn("Сохранить TXT",822,312,162,Save);
  log.ReadOnly=true;log.BackColor=ink;log.ForeColor=Color.White;log.Font=new Font("Consolas",10);
  log.BorderStyle=BorderStyle.None;log.DetectUrls=false;
  Put(log,16,351,968,293);log.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom;
  w.Got=Frame;Ports();UpdateUI();Note("Открытие порта включает только приём. Для активного опроса остановите другой мастер.");
  timer.Interval=20;timer.Tick+=delegate{Safe(Tick);};timer.Start();
  FormClosing+=delegate{timer.Stop();ClosePort();};
 }
 void Save(){
  using(SaveFileDialog d=new SaveFileDialog{Filter="Журнал UTF-8|*.txt",FileName="Vent485_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt"})
   if(d.ShowDialog()==DialogResult.OK)try{File.WriteAllText(d.FileName,log.Text,Encoding.UTF8);}catch(Exception e){MessageBox.Show(e.Message);}
 }
 void Line(string s,Color color){
  if(log.TextLength>240000){log.Select(0,50000);log.SelectedText="";}
  log.Select(log.TextLength,0);log.SelectionColor=color;
  log.AppendText(DateTime.Now.ToString("HH:mm:ss.fff")+"  "+s+"\n");log.ScrollToCaret();
 }
 void Note(string s){Line(s,Color.LightSkyBlue);}
 void UpdateUI(){
  bool idle=mode=="";
  port.Enabled=refresh.Enabled=baud.Enabled=!Open;
  target.Enabled=id.Enabled=limit.Enabled=idle;
  link.Text=Open?"Закрыть":"Открыть";once.Enabled=change.Enabled=Open&&idle;
  poll.Enabled=Open&&(idle||mode=="poll");scan.Enabled=Open&&(idle||mode=="scan");
  poll.Text=mode=="poll"?"Стоп":"Опрос 1 с";scan.Text=mode=="scan"?"Стоп":"Найти на обеих";
  status.Text=Open?port.Text+"  /  "+rate+"  •  "+(idle?"Слушаю линию":mode=="scan"?"Поиск, адрес "+idx:mode=="change"?"Настройка скорости":"Чтение, адрес "+addr):"Порт закрыт";
 }
 void ClosePort(){
  SerialPort old=p;p=null;mode="";stage="";reqId=0;w.buf.Clear();
  if(old!=null)try{old.Dispose();}catch{}UpdateUI();
 }
 void Toggle(){
  if(Open){ClosePort();Note("Порт закрыт");return;}
  if(port.Text==""){Note("Подключите адаптер и нажмите «Обновить»");return;}
  p=new SerialPort(port.Text,rate,Parity.None,8,StopBits.One){ReadTimeout=100,WriteTimeout=400};
  p.Open();UpdateUI();Note(port.Text+" • "+rate+" 8N1 • пассивный приём");
 }
 void SetRate(int v){
  if(rate==v)return;
  p.BaudRate=v;baud.SelectedItem=v.ToString();w.buf.Clear();reqId=0;UpdateUI();Note("Порт → "+v);
 }
 void Device(int a,string temp,string version,string data){
  string key=a+"@"+rate;ListViewItem row=list.Items[key];
  if(row==null){row=new ListViewItem(new[]{a.ToString(),rate.ToString(),"—","—","",""}){Name=key};list.Items.Add(row);}
  if(temp!=null)row.SubItems[2].Text=temp;if(version!=null)row.SubItems[3].Text=version;
  row.SubItems[4].Text=DateTime.Now.ToString("HH:mm:ss");row.SubItems[5].Text=data;
 }
 static int Word(byte[] a,int i){return a[i]*256+a[i+1];}
 void Frame(byte[] b,bool ok){
  string hex=Wire.Hex(b);
  if(!ok){Line("RAW  "+hex+"   •   фрагмент / CRC?",Color.SandyBrown);return;}
  int a=b[0],f=b[1];string text="";bool answer=false;
  if(a==253){
   text=b[3]==0?"Запрос настроек":"Код "+b[3]+" ("+(b[3]==2?"4800":b[3]==3?"9600":"?")+")";
   if(b[4]>0){text+=" • адрес "+b[4];answer=true;if(b[4]<=247)Device(b[4],null,null,text);}
  }else if(f>127){
   text="Ошибка Modbus "+b[2];answer=true;Device(a,null,null,text);reqId=0;
  }else if(f==3||f==4){
   if(b.Length==8){
    reqId=a;reqReg=Word(b,2);reqCount=Word(b,4);reqFn=f;reqTime=Now;
    text="№"+a+" • чтение с "+reqReg+", шт. "+reqCount;
   }else{
    answer=true;string temp=null,ver=null;
    bool known=reqId==a&&reqFn==f&&Now-reqTime<1500&&b[2]==reqCount*2;
    for(int i=0;i+1<b[2];i+=2){
     int val=Word(b,3+i),r=known?reqReg+i/2:-1;
     if(r==1&&f==3){temp=(((short)val)/10.0).ToString("F1")+" °C";text+="T "+temp+"  ";}
     else if(r==9&&f==3){ver=b[3+i]+"."+b[4+i].ToString("D2");text+="v"+ver+"  ";}
     else text+=(known?"R"+r:"слово "+(1+i/2))+"="+val+"  ";
    }
    Device(a,temp,ver,text);text="№"+a+" • "+text;
    if(known&&mode!=""&&a==idx&&reqCount==1&&reqFn==3&&reqReg==(stage=="version"?9:1)&&stage!="settle"&&stage!="switch")matched=true;
    reqId=0;
   }
  }else text="№"+a+" • запись FC"+f;
  Line((answer?"ОТВ  ":"ШИНА ")+hex+"   "+text,answer?Color.Aquamarine:Color.WhiteSmoke);
 }
 void Send(byte[] data){
  p.Write(data,0,data.Length);Line("TX   "+Wire.Hex(data),Color.Khaki);
 }
 void Ask(string s){
  stage=s;matched=false;reqId=idx;reqReg=s=="version"?9:1;reqFn=3;reqCount=1;reqTime=Now;
  Send(Wire.Read(idx,reqReg));deadline=Now+(mode=="scan"?320:850);UpdateUI();
 }
 void Begin(string m){
  if(mode!=""){Finish("Остановлено");return;}
  first=rate;step=0;found=0;idx=m=="scan"?1:addr;mode=m;
  stage="settle";deadline=Now+150;UpdateUI();
 }
 void Change(){
  goal=int.Parse(target.Text);if(goal==rate){Note("Выберите другую скорость справа.");return;}
  if(MessageBox.Show("На линии только один датчик, адрес "+addr+"? Отключите остальные датчики и остановите другой мастер. Команда смены скорости не содержит явного адреса.\n\nПеревести "+rate+" → "+goal+" бод?","Смена скорости",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)Begin("change");
 }
 void Finish(string msg){
  mode="";stage="";reqId=0;matched=false;UpdateUI();Note(msg);
 }
 void Tick(){
  if(p==null)return;
  if(!Open){ClosePort();Note("Нет связи с адаптером");return;}
  int n=Math.Min(4096,p.BytesToRead);
  if(n>0){byte[] b=new byte[n];int got=p.Read(b,0,n);last=Now;w.Feed(b.Take(got).ToArray(),false);}
  else if(w.buf.Count>0&&Now-last>160)w.Feed(new byte[0],true);
  if(mode==""||Now<deadline&&(!matched||Now-reqTime<110))return;
  if(stage=="settle"||stage=="wait"){Ask("temp");return;}
  if(stage=="switch"){SetRate(goal);Ask("verify");return;}
  if(mode=="change"){
   if(stage=="verify"){Finish(matched?"Подтверждено чтением температуры на "+goal+" бод":"Смена не подтверждена. Запустите поиск на обеих скоростях.");return;}
   if(!matched){Finish("Нет ответа от выбранного адреса. Команда изменения не отправлена.");return;}
   matched=false;reqId=0;Send(Wire.Speed(goal));stage="switch";deadline=Now+900;return;
  }
  if(mode=="scan"){
   if(matched&&stage=="temp"){found++;Ask("version");return;}
   if(++idx>limit.Value){
    if(step++==1){SetRate(first);Finish("Поиск завершён. Ответов на чтение температуры: "+found+". Выберите строку двойным щелчком.");return;}
    idx=1;SetRate(first==4800?9600:4800);
   }
   Ask("temp");return;
  }
  if(!matched)Note("№"+idx+" • нет ответа: "+(stage=="temp"?"температура":"версия"));
  if(mode=="poll"){matched=false;stage="wait";deadline=reqTime+1000;return;}
  if(stage=="temp"&&matched)Ask("version");else Finish("Чтение завершено");
 }
 public static void Test(){
  string[] frames={"03-03-00-01-00-02-94-29","03-03-04-00-F0-00-00-D9-C0","FD-FD-FD-02-00-E8-E8","FD-FD-FD-02-03-A8-E9","FD-FD-FD-03-00-E9-78","FD-FD-FD-03-03-A9-79","03-03-00-09-00-01-55-EA","03-03-02-04-00-C3-44","03-03-00-01-00-01-D4-28","03-03-02-00-F6-41-C2","03-03-00-01-00-01-D4-28","03-03-02-00-F5-01-C3"};
  byte[] stream=String.Join("-",frames).Split('-').Select(x=>Convert.ToByte(x,16)).ToArray();
  for(int n=1;n<=stream.Length;n++){
   Wire parser=new Wire();List<string> seen=new List<string>();parser.Got=(a,ok)=>{if(ok)seen.Add(BitConverter.ToString(a));};
   parser.Feed(new byte[]{8,132,244,255,8,0,3},false);
   for(int i=0;i<stream.Length;i+=n)parser.Feed(stream.Skip(i).Take(n).ToArray(),false);
   parser.Feed(new byte[0],true);
   if(!seen.SequenceEqual(frames))throw new Exception("split "+n+" "+String.Join(" ",seen));
  }
  if(BitConverter.ToString(Wire.Speed(4800))!=frames[2]||BitConverter.ToString(Wire.Speed(9600))!=frames[4]||BitConverter.ToString(Wire.Read(3,1))!=frames[8]||BitConverter.ToString(Wire.Read(3,9))!=frames[6])throw new Exception("TX");
  Console.WriteLine("PASS 12 frames, "+stream.Length+" chunk sizes, noise, TX");
 }
 [STAThread] static void Main(string[] args){
  if(args.Contains("--test")){Test();return;}
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  if(args.Contains("--bench-test")){Bench.Verify();return;} if(args.Contains("--bench")){Application.Run(new Bench());return;} using(Panel485 form=new Panel485()){
   if(args.Contains("--ui-test")){
    form.CreateControl();form.w.Feed(new byte[]{3,3,0,1,0,1,212,40,3,3,2,0,246,65,194},true);
    if(form.list.Items.Count!=1||form.list.Items[0].SubItems[2].Text!=(24.6).ToString("F1")+" °C")throw new Exception("UI");
    Console.WriteLine("UI PASS");return;
   }
   Application.Run(form);
  }
 }
}
