using System;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;
using System.IO.Ports;

partial class ActiveForm {
 NumericUpDown rawId,rawReg,rawCount;
 ComboBox rawFc;
 public static string Word(int v){return "0x"+v.ToString("X4")+" / "+unchecked((short)v);}
 static string Bits(int v){return Convert.ToString(v,2).PadLeft(16,'0');}
 NumericUpDown Field(string caption,int x,int w,int min,int max,int value){
  Controls.Add(new Label{Text=caption,Left=x,Top=61,Width=w,Height=28});
  var box=new NumericUpDown{Left=x+w,Top=57,Minimum=min,Maximum=max,Value=value,Width=max>247?90:67};
  Controls.Add(box);return box;
 }
 bool Busy(){return run||(th!=null&&th.IsAlive);}
 void RawControls(){
  rawId=Field("ID",13,25,1,247,map.Count==0?1:map.Values.First().id);
  rawFc=new ComboBox{Left=117,Top=57,Width=83,DropDownStyle=ComboBoxStyle.DropDownList};
  rawFc.Items.AddRange(new object[]{"FC03","FC04"});rawFc.SelectedIndex=0;Controls.Add(rawFc);
  rawReg=Field("С регистра",212,86,0,65535,0);rawCount=Field("Слов",399,49,1,125,1);
  var add=new Button{Left=528,Top=53,Width=126,Height=34,Text="+ Добавить"};
  var reset=new Button{Left=661,Top=53,Width=126,Height=34,Text="Убрать RAW"};
  Controls.Add(add);Controls.Add(reset);
  grid.Columns[4].Width=107;grid.Columns[5].Width=193;grid.Columns[5].HeaderText="Название / биты";
  grid.Columns[6].HeaderText="U16";grid.Columns[7].HeaderText="Значение / HEX и I16";grid.Columns[7].Width=174;
  grid.Columns[8].Width=132;
  add.Click+=delegate{
   if(Busy()){line="Сначала остановите опрос.";return;}
   AddWords((int)rawId.Value,3+rawFc.SelectedIndex,(int)rawReg.Value,(int)rawCount.Value,null);
  };
  reset.Click+=delegate{
   if(Busy()){line="Сначала остановите опрос.";return;}
   grid.EndEdit();
   for(int i=grid.Rows.Count-1;i>=0;i--){
    Entry e=(Entry)grid.Rows[i].Tag;if(e.reg.type!="WORD")continue;
    map.Remove(Key(e.id,e.reg.fc,e.reg.r));grid.Rows.RemoveAt(i);
   }
   start.Enabled=map.Count>0;line="Ручные строки удалены из опроса. Проект сохранён в памяти.";
  };
 }
 public void Seed(List<Device> ds){
  if(ds.Count==0)return;
  foreach(var d in ds)AddWords(d.id,d.probeFc,d.probeReg,1,d.probeValue);
  rawId.Value=ds[0].id;rawFc.SelectedIndex=ds[0].probeFc-3;rawReg.Value=ds[0].probeReg;
  line="Без профиля • U16, HEX / I16 и биты. «Поиск» — предыдущая проба. Нажмите «Запустить» для чтения.";
 }
 void AddWords(int id,int fc,int first,int count,int? previous){
  if(first+count>65536){line="Последний регистр должен быть не больше 65535.";return;}
  int added=0;
  for(int i=first;i<first+count;i++){
   int key=Key(id,fc,i);if(map.ContainsKey(key))continue;
   var r=new Reg{r=i,fc=fc,type="WORD",name="R"+i,scale=1,unit=""};
   var e=new Entry{id=id,reg=r,value=previous??0};
   int row=grid.Rows.Add(true,id,fc,i,"Без профиля",previous.HasValue?Bits(e.value):"—",previous.HasValue?e.value.ToString():"—",previous.HasValue?Word(e.value):"—",previous.HasValue?"Поиск":"—");
   grid.Rows[row].Tag=e;map.Add(key,e);added++;
  }
  start.Enabled=map.Count>0;line="Добавлено: "+added+" • уже в таблице: "+(count-added)+" • чтение по одному слову, адреса DEC с нуля.";
 }
 public static void RawTest(){
  using(var f=new ActiveForm(false,new SerialPort("COM6",9600),new List<Device>(),new Dictionary<string,List<Reg>>())){
   f.Show();Application.DoEvents();
   f.Seed(new List<Device>{new Device{id=3,probeReg=1,probeFc=4,probeValue=65526}});
   if(!f.start.Enabled||f.grid.Rows[0].Cells[7].Value.ToString()!="0xFFF6 / -10"||f.rawFc.SelectedIndex!=1)throw new Exception("seed");
   f.AddWords(3,4,0,3,null);f.AddWords(3,3,65535,2,null);
   if(f.map.Count!=3||f.grid.Rows.Count!=3)throw new Exception("range");
   f.Controls.OfType<Button>().First(x=>x.Text=="Убрать RAW").PerformClick();
   if(f.map.Count!=0||f.grid.Rows.Count!=0||f.start.Enabled)throw new Exception("clear RAW");
   f.Close();
  }
  Console.WriteLine("PASS raw seed, hex, signed, range, duplicate, clear");
 }
}
