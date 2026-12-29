using System;
using System.IO;
using System.IO.Compression;
using System.Web.Script.Serialization;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Globalization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

class ProfileFile {
 public string format="",model="",source="",bus="";
 public int address,delayMs=0,timeoutMs,attempts;
 public List<PointDef> points=new List<PointDef>();
 public Obj originalSettings;
 public List<Reg> Compile(out int skipped){
  if(format!="buslab.device/1"||String.IsNullOrWhiteSpace(model)||model.Length>150||model.IndexOfAny(new[]{';','\r','\n'})>=0||points==null||points.Count==0||points.Count>10000||delayMs<0||delayMs>5000||address<0||address>247)throw new Exception("Проверьте версию, модель, ID, задержку и список точек");
  var rows=new List<Reg>();var keys=new HashSet<int>(); skipped=0;
  foreach(var p in points){
   if(p==null||String.IsNullOrWhiteSpace(p.name)||p.reg<0||p.reg>65535||p.words<1||p.words>125||p.reg+p.words>65536||p.read<0||p.read>127||p.write<0||p.write>127||p.read+p.write==0||p.read==6||p.write==3||p.write==4||!(p.scale>0&&p.scale<1e10)||!new[]{"RAW","U16","I16","BITS","VER"}.Contains(p.type))
    throw new Exception("Ошибка точки №"+(points.IndexOf(p)+1)+" • "+model);
   foreach(int fc in new[]{p.read,p.write}){
    if(fc==0)continue;
    if(p.words!=1||!((fc==3||fc==4)&&p.read==fc||fc==6&&p.write==fc)||p.read==p.write){skipped++;continue;}
    if(!keys.Add(fc*65536+p.reg)){if(p.owen==null)throw new Exception("Повтор FC"+fc+" R"+p.reg);skipped++;continue;}
    rows.Add(new Reg{r=p.reg,fc=fc,type=p.type,name=p.name,unit=p.unit,scale=p.scale,delay=delayMs});
   }
  }
  return rows;
 }
}
class PointDef{
 public string name="",type="RAW",unit="",comment="";
 public int reg=-1,words=1,read,write;
 public double scale=1;
 public Obj owen;
}
static class ProfileIO {
 static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=24000000,RecursionLimit=256};}
 static int N(Obj o,string key,int def=0){return o.ContainsKey(key)?Convert.ToInt32(o[key]):def;}
 static string S(Obj o,string key){return o.ContainsKey(key)?Convert.ToString(o[key]):"";}
 static IEnumerable<Obj> Items(Obj o,string key){
  var items=o.ContainsKey(key)?o[key] as System.Collections.IList:null;
  if(items!=null)foreach(var x in items.OfType<Obj>())yield return x;
 }
 static Obj Part(ZipArchive z,string name){
  var entry=z.GetEntry(name);
  if(entry==null||entry.Length>22000000)throw new Exception("Нет секции "+name+" или превышен лимит 22 МБ");
  using(var reader=new StreamReader(entry.Open(),Encoding.UTF8,true))return Json().Deserialize<Obj>(reader.ReadToEnd());
 }
 static ProfileFile From(Obj t,string name,string src,bool project){
  var x=new ProfileFile{format="buslab.device/1",model=name,source=src,bus=S(t,"InterfaceName"),address=N(t,"Address"),timeoutMs=N(t,project?"ResponseTimeout":"TimeOut"),attempts=N(t,project?"AttemptCount":"Attempts")};
  foreach(var v in Items(t,"VariableModels")){
   var p=new PointDef{name=S(v,"Name"),reg=N(v,"Register",-1),words=N(v,"RegisterCount",1),read=N(v,"ReadFunction"),write=N(v,"WriteFunction"),comment=S(v,"Comment"),owen=v};
   x.points.Add(p);
  }
  x.originalSettings=t.Where(a=>a.Key!="VariableModels").ToDictionary(a=>a.Key,a=>a.Value);
  return x;
 }
 public static List<ProfileFile> Read(string path){
  if(new FileInfo(path).Length>24000000)throw new Exception("Файл больше 24 МБ");
  var l=new List<ProfileFile>();
  if(path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
   string data=File.ReadAllText(path,Encoding.UTF8);
   if(!data.Contains("\"format\""))throw new Exception("Нет format");
   l.Add(Json().Deserialize<ProfileFile>(data));
  }else using(var s=File.OpenRead(path))using(var z=new ZipArchive(s,ZipArchiveMode.Read)){
   if(path.EndsWith(".owle",StringComparison.OrdinalIgnoreCase)){
    foreach(var doc in Part(z,"Project").Values.OfType<Obj>())
     foreach(var dev in Items(doc,"ProjectSettingModels").Where(t=>t.ContainsKey("ResponseTimeout")&&t.ContainsKey("VariableModels")))
      l.Add(From(dev,S(dev,"Name"),Path.GetFileName(path),true));
   }else l.Add(From(Part(z,"Template"),S(Part(z,"MetaData"),"Name"),Path.GetFileName(path),false));
  }
  if(l.Count==0)throw new Exception("Нет сетевых устройств поддерживаемой версии");
  return l;
 }
 static object SortKeys(object obj){
  var d=obj as Obj;
  if(d!=null){
   var sorted=new SortedDictionary<string,object>(StringComparer.Ordinal);
   foreach(var pair in d)sorted.Add(pair.Key,SortKeys(pair.Value));
   return sorted;
  }
  var list=obj as System.Collections.IList;
  if(list!=null)return list.Cast<object>().Select(SortKeys).ToArray();
  return obj;
 }
 public static string Encode(ProfileFile x){
  var json=Json();string s=json.Serialize(SortKeys(json.DeserializeObject(json.Serialize(x))));var b=new StringBuilder();int indent=0;bool quoted=false,inString=false;
  foreach(char c in s){
   if(quoted){b.Append(c);quoted=false;continue;}
   if(c=='\\'&&inString){quoted=true;b.Append(c);continue;}
   if(c=='"')inString=!inString;
   if(!inString&&(c=='}'||c==']'))b.AppendLine().Append(' ',2*--indent);
   b.Append(c);
   if(!inString){
    if(c=='{'||c=='[')indent++;
    if(c=='{'||c=='['||c==',')b.AppendLine().Append(' ',2*indent);
    if(c==':')b.Append(' ');
   }
  }
  return b.ToString();
 }
 public static string Save(ProfileFile x,string dir,bool project){
  int skip;x.Compile(out skip);
  string text=Encode(x);
  string stem=""+(project?"ID"+x.address+" ":"")+x.model;
  foreach(char c in Path.GetInvalidFileNameChars())stem=stem.Replace(c,'_');
  stem=stem.Trim().TrimEnd('.');
  if(stem.Length>75)stem=stem.Substring(0,75);
  for(int i=1;i<10000;i++){
   string key=stem+(i==1?"":" ("+i+")");
   string file=Path.Combine(dir,key+".bld.json");
   if(File.Exists(Path.Combine(dir,key+".csv")))continue;
   if(File.Exists(file)){if(File.ReadAllText(file)==text)return key;continue;}
   using(var w=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))w.Write(text);
   return key;
  }
  throw new Exception("Слишком много одноимённых профилей");
 }
 public static string Installed{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Owen Logic","Library");}}
}



partial class BusLab {
 string DirProfiles {get{return Path.Combine(root,"Profiles");}}
 void Manual(){System.Diagnostics.Process.Start("notepad.exe","\""+Path.Combine(root,"Passport_RU.txt")+"\"");}
 void ImportMenu(){
  MenuBox("Импорт устройств",new[]{"Библиотека ОВЕН Logic на этом ПК","Открыть шаблоны .dvtpe или .bld.json","Загрузить сеть из проекта .owle","Из паспорта прибора • инструкция"},delegate(int i){
   if(i==3){Manual();return;}
   if(port!=null)throw new Exception("Остановите приём перед импортом.");
   if(i==0 && Directory.Exists(ProfileIO.Installed)){
    var paths=Directory.GetFiles(ProfileIO.Installed,"*.dvtpe",SearchOption.AllDirectories);
    if(paths.Length>0){ImportFiles(paths,false);return;}
   }
   using(var d=new OpenFileDialog{Multiselect=i!=2,Title=i==0?"Библиотека не найдена. Выберите шаблоны ОВЕН":"Импорт",Filter=i==2?"Проект ОВЕН Logic|*.owle":"Профили ОВЕН и BusLab|*.dvtpe;*.bld.json"}){
    if(d.ShowDialog(this)==DialogResult.OK)ImportFiles(d.FileNames,i==2);
   }
  });
 }
 void ImportFiles(string[] files,bool project){
  var errors=new List<string>();var profiles=new List<ProfileFile>();
  foreach(var path in files){
   try{foreach(var x in ProfileIO.Read(path)){
    try{int skipped;x.Compile(out skipped);profiles.Add(x);}
    catch(Exception e){errors.Add(Path.GetFileName(path)+" • "+e.Message);}
   }}catch(Exception e){errors.Add(Path.GetFileName(path)+" • "+e.Message);}
  }
  if(errors.Count>0)MessageBox.Show(String.Join("\n",errors.Take(12)),"Пропущено при чтении • "+errors.Count);
  if(profiles.Count==0)return;
  using(var f=new Form{Text=project?"Импорт сети ОВЕН Logic":"Библиотека устройств   /   Импорт",BackColor=bg,ForeColor=Color.White,Font=Font,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(970,555),MinimumSize=new Size(820,490)}){
   var list=new ListView{CheckBoxes=true,View=View.Details,FullRowSelect=true,BackColor=card,ForeColor=Color.White,BorderStyle=BorderStyle.None,HideSelection=false};
   list.SetBounds(16,60,938,366);list.Anchor=(AnchorStyles)15;
   string[] titles={"Модель","ID","Точки","Работает¹","Пропуск¹","Линия","Файл"};
   int[] widths={218,48,61,92,89,92,305};
   for(int i=0;i<titles.Length;i++)list.Columns.Add(titles[i],widths[i]);
   foreach(var x in profiles.OrderBy(a=>project?a.bus:a.model).ThenBy(a=>a.address)){
    int skip;int count=x.Compile(out skip).Count;
    var row=new ListViewItem(new[]{x.model,x.address.ToString(),x.points.Count.ToString(),count.ToString(),skip.ToString(),x.bus,x.source}){Tag=x,Checked=true};
    if(skip>0)row.ForeColor=Color.Khaki;
    list.Items.Add(row);
   }
   var title=new Label{Left=16,Top=16,Width=650,Height=34,Font=new Font("Segoe UI",12)};
   Action update=delegate{title.Text="Выбрано "+list.CheckedItems.Count+" из "+list.Items.Count+"    •    "+list.CheckedItems.Cast<ListViewItem>().Sum(a=>((ProfileFile)a.Tag).points.Count)+" переменных";};
   list.ItemChecked+=delegate{if(f.Visible)update();};update();
   var tip=new Label{Left=16,Top=437,Width=930,Height=55,Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right,Text="¹ Число операций чтения и записи. Жёлтый — часть операций доступна только в JSON. RAW — проверьте масштаб по паспорту.\n"+(project?"Выберите одну линию. Сеанс заменится, скорость и формат порта остаются текущими.":"Профили сохраняются в Profiles. Адреса сеанса не меняются. Существующие файлы остаются на месте.")};
   var ok=new Button{Text=project?"Загрузить сеть":"Импортировать",BackColor=accent,FlatStyle=FlatStyle.Flat,Left=752,Top=501,Width=200,Height=37,Anchor=AnchorStyles.Bottom|AnchorStyles.Right};
   var all=new Button{Text="Все",Left=713,Top=12,Width=106,Height=33,BackColor=card,FlatStyle=FlatStyle.Flat};
   var none=new Button{Text="Снять все",Left=832,Top=12,Width=120,Height=33,BackColor=card,FlatStyle=FlatStyle.Flat};
   all.Click+=delegate{foreach(ListViewItem r in list.Items)r.Checked=true;};
   none.Click+=delegate{foreach(ListViewItem r in list.Items)r.Checked=false;};
   var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,Left=16,Top=501,Width=120,Height=37,Anchor=AnchorStyles.Left|AnchorStyles.Bottom,BackColor=card,FlatStyle=FlatStyle.Flat};
   f.Controls.AddRange(new Control[]{list,title,tip,ok,all,none,cancel});f.CancelButton=cancel;
   ok.Click+=delegate{Try(delegate{
    var chosen=list.CheckedItems.Cast<ListViewItem>().Select(a=>(ProfileFile)a.Tag).ToList();
    if(chosen.Count==0)throw new Exception("Отметьте хотя бы одно устройство");
    if(project&&(chosen.Select(x=>x.bus).Distinct().Count()>1||chosen.Any(x=>x.address<1)||chosen.Select(x=>x.address).Distinct().Count()!=chosen.Count))throw new Exception("Выберите одну линию с уникальными ID 1–247");
    if(project&&feed.devices.Count>0&&MessageBox.Show("Заменить текущий сеанс? Несохранённые данные будут потеряны.","Импорт",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
    var keys=chosen.Select(x=>ProfileIO.Save(x,DirProfiles,project)).ToArray();
    LoadLib();
    if(!keys.All(k=>feed.profiles.ContainsKey(k)))throw new Exception("Ошибка повторной проверки библиотеки");
    if(project){
     Clear();for(int j=0;j<keys.Length;j++){var d=feed.Get(chosen[j].address);d.profile=keys[j];d.name=chosen[j].model;}
     SelectId(chosen[0].address);PaintAll();
    }
    models.SelectedItem=keys[0];dirty=true;
    note.Text="Импортировано "+keys.Length+" • "+(project?"Проверьте линию и сохраните проект .blp.":"Выберите ID и нажмите «Назначить».")+" Файлы в Profiles.";
    f.Close();
   });};
   f.ShowDialog(this);
  }
 }
}

partial class BusLab {
 public void TestProfiles(){
  var dir=Path.Combine(Path.GetTempPath(),"BL_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
  try{
   var sampleFile=Path.Combine(root,"Examples","TH-485_Field.bld.json");
   var profile=ProfileIO.Read(sampleFile).Single();int skip;
   string key=ProfileIO.Save(profile,dir,false);
   if(ProfileIO.Save(profile,dir,false)!=key)throw new Exception("repeat");
   var saved=ProfileIO.Read(Path.Combine(dir,key+".bld.json")).Single();
   var regs=saved.Compile(out skip);
   if(skip!=0||regs.Single().delay!=50||!regs[0].Show(65526).Contains("-1 "))throw new Exception("I16");
   ReadLog(Path.Combine(root,"Sensor03.bus"));
   feed.profiles[key]=regs;feed.Get(3).profile=key;
   if(!feed.Decode(feed.Get(3).latest).Replace(',','.').Contains("24.5"))throw new Exception("replay");
   profile.delayMs=77;if(ProfileIO.Save(profile,dir,false)==key)throw new Exception("overwrite");
   bool caught=false;profile.points[0].reg=65536;try{profile.Compile(out skip);}catch{caught=true;}
   if(!caught)throw new Exception("invalid register");
   string oldRoot=root;
   try{
    root=dir;Directory.CreateDirectory(DirProfiles);
    var paths=Environment.GetCommandLineArgs().Skip(2).ToArray();
    Show();Application.DoEvents();
    foreach(string path in paths){
     Clear();
     var pathsToImport=Directory.Exists(path)?Directory.GetFiles(path,"*.dvtpe",SearchOption.AllDirectories):new[]{path};
     bool project=path.EndsWith(".owle");
     BeginInvoke((Action)delegate{
      var box=Application.OpenForms.Cast<Form>().Last();
      var btn=box.Controls.OfType<Button>().First(t=>t.Text==(project?"Загрузить сеть":"Импортировать"));
      btn.PerformClick();
     });
     ImportFiles(pathsToImport,project);
     if(project&&feed.devices.Count!=28)throw new Exception("project mapping");
     if(!project&&feed.profiles.Count!=pathsToImport.Length)throw new Exception("library load");
     Console.WriteLine("UI import profiles "+feed.profiles.Count+" devices "+feed.devices.Count);
    }
    Close();
   }finally{
    root=oldRoot;
    string sub=Path.Combine(dir,"Profiles");
    foreach(string file in Directory.GetFiles(sub,"*.bld.json"))File.Delete(file);
    Directory.Delete(sub);
   }
   Console.WriteLine("PASS JSON, signed, delay, replay, duplicate, conflict, bounds");
   foreach(string path in Environment.GetCommandLineArgs().Skip(2)){
    var paths=Directory.Exists(path)?Directory.GetFiles(path,"*.dvtpe",SearchOption.AllDirectories):new[]{path};
    int count=0,total=0,ops=0,arch=0;var keys=new HashSet<string>();
    foreach(var file in paths)foreach(var x in ProfileIO.Read(file)){
     var k=ProfileIO.Save(x,dir,file.EndsWith(".owle"));keys.Add(k);
     var copy=ProfileIO.Read(Path.Combine(dir,k+".bld.json")).Single();
     if(copy.points.Count!=x.points.Count||copy.model!=x.model||copy.address!=x.address||copy.timeoutMs!=x.timeoutMs)throw new Exception("roundtrip "+k);
     int c=copy.Compile(out skip).Count;if(c==0)arch++;
     count++;total+=copy.points.Count;ops+=c;
    }
    Console.WriteLine("PASS imported "+count+" unique "+keys.Count+" points "+total+" operations "+ops+" archive-only "+arch);
   }
  }finally{
   foreach(string file in Directory.GetFiles(dir,"*.bld.json"))File.Delete(file);
   Directory.Delete(dir);
  }
 }
}
