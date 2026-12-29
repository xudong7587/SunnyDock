using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// Local API-equivalent value, using the CW Windows reporter's model rates.
// No account API, credentials, network requests or subscription billing.
internal static class QuotaValue {
    internal const double UsdCnyRate=7.2;
    internal sealed class Period {
        internal long Tokens;
        internal double Usd;
        internal double Rate=UsdCnyRate;
        internal double Cny { get { return Usd*Rate; } }
        internal bool TokensAvailable=true,CostAvailable=true,Partial;
        internal bool Estimated;
        internal void Add(Period p){
            Tokens+=p.Tokens; Usd+=p.Usd; Estimated|=p.Estimated;
        }
        internal Period Copy(){return (Period)MemberwiseClone();}
    }
    internal sealed class Snapshot {
        internal DateTime At;
        internal bool Partial;
        internal bool Cw,Stale;
        internal double Rate=UsdCnyRate;
        internal int Devices;
        internal Period Day=new Period(),Week=new Period(),Month=new Period(),Total=new Period();
        internal Snapshot Preview(){
            return new Snapshot { At=At,Partial=true,Day=Day.Copy(),Week=Week.Copy(),Month=Month.Copy(),Total=Total.Copy() };
        }
        internal void Include(Entry entry,DateTime today){
            DateTime monday=today.AddDays(-(((int)today.DayOfWeek+6)%7));
            foreach(var row in entry.Days){
                var date=new DateTime(row.Key);
                if(date==today)Day.Add(row.Value);
                if(date>=monday&&date<monday.AddDays(7))Week.Add(row.Value);
                if(date.Year==today.Year&&date.Month==today.Month)Month.Add(row.Value);
                Total.Add(row.Value);
            }
        }
    }
    sealed class Rate {
        internal readonly string Name;
        internal readonly double Input,Cached,Output;
        internal readonly bool LongContext;
        internal Rate(string name,double input,double cached,double output,bool high=false){
            Name=name; Input=input; Cached=cached; Output=output; LongContext=high;
        }
    }
    // Per million tokens. Index 0 is CW's unknown-model estimate at the
    // higher Sol rates. Bump CacheVersion when prices or indices change.
    static readonly Rate[] Prices={
        new Rate("",8,.8,30),
        new Rate("gpt-6-astra",10,1,50,true),
        new Rate("gpt-5.6-sol",4,.4,20,true),new Rate("gpt-5.6",4,.4,20,true),
        new Rate("gpt-5.6-terra",2,.2,12,true),new Rate("gpt-5.6-luna",.2,.02,1.2,true),
        new Rate("gpt-5.5",5,.5,30,true),new Rate("gpt-5.4",2.5,.25,15,true),
        new Rate("gpt-5.4-mini",.75,.075,4.5,true),new Rate("gpt-5.4-nano",.2,.02,1.25,true),
        new Rate("gpt-5.2",1.75,.175,14),new Rate("codex-mini-latest",1.5,.375,6)
    };
    static int RateIndex(string model){
        model=model.Trim().ToLowerInvariant();
        int suffix=model.IndexOf("-202",StringComparison.Ordinal);
        if(suffix>0)model=model.Substring(0,suffix);
        for(int i=1;i<Prices.Length;i++)if(Prices[i].Name==model)return i;
        return 0;
    }
    static void Charge(Period day,int index,long[] usage){
        var price=Prices[index];
        long input=usage[0],cached=Math.Min(input,usage[1]),output=usage[2];
        // Reasoning is included in output. Keep it only for deduplication.
        long total=usage[4]>0?usage[4]:input+output;
        bool high=price.LongContext&&input>272000;
        if(index==0){
            day.Estimated|=total>0;
            output+=Math.Max(0,total-input-output);
        }
        day.Tokens+=total;
        day.Usd+=(((input-cached)*price.Input+cached*price.Cached)*(high?2:1)+
                  output*price.Output*(high?1.5:1))/1000000d;
    }

    // Each source is opened read-only. Only the timestamp and the bounded
    // model identifier are decoded as strings. Skip other JSON values in
    // place, so a message containing a sample token event cannot be counted.
    static int Space(byte[] b,int p,int end){
        while(p<end&&b[p]<=32)p++;
        return p;
    }
    static bool Is(byte[] b,int p,int end,string key){
        if(p<0||p+key.Length+1>=end||b[p]!='"'||b[p+key.Length+1]!='"')return false;
        for(int i=0;i<key.Length;i++)if(b[p+i+1]!=key[i])return false;
        return true;
    }
    static int SkipValue(byte[] b,int p,int end){
        int depth=0;
        for(;p<end;p++){
            byte v=b[p];
            if(v=='"'){
                while(++p<end){
                    if(b[p]=='"')break;
                    if(b[p]=='\\')p++;
                }
            }else if(v=='{'||v=='[')depth++;
            else if(v=='}'||v==']'){if(depth==0)break;depth--;}
            else if(v==','&&depth==0)break;
        }
        return p;
    }
    static int Field(byte[] b,int p,int end,string name){
        if(p<0||p>=end||b[p]!='{')return -1;
        while((p=Space(b,p+1,end))<end&&b[p]=='"'){
            bool found=Is(b,p,end,name);
            int quote=Array.IndexOf(b,(byte)'"',p+1,end-p-1);
            if(quote<0)return -1;
            p=Space(b,quote+1,end);
            if(p>=end||b[p]!=':')return -1;
            p=Space(b,p+1,end);
            if(found)return p<end?p:-1;
            p=SkipValue(b,p,end);
            if(p>=end||b[p]!=',')break;
        }
        return -1;
    }
    static string Text(byte[] b,int p,int end){
        if(p<0||b[p]!='"')return "";
        int quote=Array.IndexOf(b,(byte)'"',p+1,Math.Min(96,end-p-1));
        return quote<0?"":Encoding.ASCII.GetString(b,p+1,quote-p-1);
    }
    static readonly string[] CounterNames={"input_tokens","cached_input_tokens","output_tokens","reasoning_output_tokens","total_tokens"};
    static void Counters(byte[] b,int p,int end,long[] usage,int offset){
        for(int i=0;i<CounterNames.Length;i++){
            int q=Field(b,p,end,CounterNames[i]);
            if(q<0)continue;
            long n=0;
            while(q<end&&b[q]>='0'&&b[q]<='9'){
                if(n>1000000000000L){n=0;break;}
                n=n*10+(b[q++]-'0');
            }
            usage[offset+i]=n;
        }
    }
    internal sealed class Entry {
        internal long Length,Stamp,Offset;
        internal bool SkipTail;
        internal int Model;
        internal long[] Last;
        internal readonly Dictionary<long,Period> Days=new Dictionary<long,Period>();
        internal void Record(byte[] b,int start,int end,DateTime fallback){
            if(start+3<=end&&b[start]==0xef&&b[start+1]==0xbb&&b[start+2]==0xbf)start+=3;
            start=Space(b,start,end);
            int type=Field(b,start,end,"type");
            bool context=Is(b,type,end,"turn_context");
            if(!context&&!Is(b,type,end,"event_msg"))return;
            int payload=Field(b,start,end,"payload");
            if(context){
                string model=Text(b,Field(b,payload,end,"model"),end);
                if(!String.IsNullOrWhiteSpace(model))Model=RateIndex(model);
                return;
            }
            if(!Is(b,Field(b,payload,end,"type"),end,"token_count"))return;
            int info=Field(b,payload,end,"info");
            int last=Field(b,info,end,"last_token_usage");
            if(last<0||b[last]!='{')return;
            int cumulative=Field(b,info,end,"total_token_usage");
            long[] usage=new long[10];
            Counters(b,last,end,usage,0);
            if(cumulative>=0&&b[cumulative]=='{'){
                Counters(b,cumulative,end,usage,5);
                if(SameCounts(Last,usage))return;
                Last=usage;
            }else Last=null;
            DateTime stamp;
            if(!DateTime.TryParse(Text(b,Field(b,start,end,"timestamp"),end),CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out stamp))stamp=fallback;
            long date=stamp.ToLocalTime().Date.Ticks;
            Period day;
            if(!Days.TryGetValue(date,out day))Days[date]=day=new Period();
            Charge(day,Model,usage);
        }
        static bool SameCounts(long[] a,long[] b){
            if(a==null)return false;
            for(int i=0;i<b.Length;i++)if(a[i]!=b[i])return false;
            return true;
        }
        internal void Scan(FileInfo file,byte[] buffer){
            Length=file.Length;
            Stamp=file.LastWriteTimeUtc.Ticks;
            DateTime fallback=file.LastWriteTimeUtc;
            using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan)){
                input.Position=Offset;
                int carry=0;
                bool discard=SkipTail;
                while(input.Position<Length){
                    int bytes=input.Read(buffer,carry,(int)Math.Min(buffer.Length-carry,Length-input.Position));
                    if(bytes==0)throw new EndOfStreamException();
                    int end=carry+bytes,p=0;
                    for(;;){
                        int newline=Array.IndexOf(buffer,(byte)'\n',p,end-p);
                        if(newline<0)break;
                        if(!discard)Record(buffer,p,newline,fallback);
                        discard=false;
                        p=newline+1;
                        Offset=input.Position-end+p;
                    }
                    carry=end-p;
                    // Tool output can be megabytes long. Keep only a bounded
                    // header across buffers and skip to the next line.
                    if(discard||carry==buffer.Length){
                        if(!discard)Record(buffer,0,end,fallback);
                        discard=true;
                        carry=0;
                    }else if(carry>0&&p>0)Buffer.BlockCopy(buffer,p,buffer,0,carry);
                }
                // A very large output can still be growing. Its header was
                // already inspected, so never scan that prefix again.
                SkipTail=discard;
                if(discard)Offset=Length;
                // Do not advance over an incomplete usage record.
                if(carry>0){
                    int end=carry;
                    while(end>0&&buffer[end-1]<=32)end--;
                    if(end>0&&buffer[end-1]=='}'&&Complete(buffer,end)){
                        Record(buffer,0,end,fallback);
                        Offset=Length;
                    }
                }
            }
        }
        static bool Complete(byte[] b,int end){
            int start=Space(b,0,end);
            if(start>=end||b[start]!='{')return false;
            do{start=SkipValue(b,start+1,end);}while(start<end&&b[start]==',');
            return start==end-1;
        }
    }

    // Fixed-size summary first so the popup can show the last result
    // without walking the session folders. No text or path is serialized.
    const int CacheVersion=2;
    static string CachePath {get{return Path.Combine(Shell.Dir,"quota-value.bin");}}
    static string Home(){
        string home=Environment.GetEnvironmentVariable("CODEX_HOME");
        return String.IsNullOrWhiteSpace(home)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"):home;
    }
    static byte[] Key(string identity){
        using(var hash=SHA256.Create())return hash.ComputeHash(Encoding.UTF8.GetBytes(identity));
    }
    static byte[] HomeKey(string home){
        return Key(Path.GetFullPath(home).ToUpperInvariant()+"\n"+TimeZoneInfo.Local.Id);
    }
    static void WritePeriod(BinaryWriter writer,Period p){
        writer.Write(p.Tokens);writer.Write(p.Usd);writer.Write(p.Estimated);
    }
    static Period ReadPeriod(BinaryReader reader){
        var p=new Period {Tokens=reader.ReadInt64(),Usd=reader.ReadDouble(),Estimated=reader.ReadBoolean()};
        if(p.Tokens<0||p.Usd<0||Double.IsNaN(p.Usd)||Double.IsInfinity(p.Cny))throw new InvalidDataException();
        return p;
    }
    static Snapshot Load(string path,string home,DateTime now,Dictionary<string,Entry> entries){
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var reader=new BinaryReader(file)){
                if(file.Length>32*1024*1024||reader.ReadInt32()!=CacheVersion||
                    Convert.ToBase64String(reader.ReadBytes(32))!=Convert.ToBase64String(HomeKey(home)))return null;
                var summary=new Snapshot {At=new DateTime(reader.ReadInt64(),DateTimeKind.Local),Partial=reader.ReadBoolean(),
                    Day=ReadPeriod(reader),Week=ReadPeriod(reader),Month=ReadPeriod(reader),Total=ReadPeriod(reader)};
                if(entries==null&&summary.At.Date==now.Date)return summary;
                var rollover=new Snapshot {At=summary.At,Partial=true};
                int count=reader.ReadInt32();
                if(count<0||count>250000)return null;
                for(int i=0;i<count;i++){
                    string key=Convert.ToBase64String(reader.ReadBytes(32));
                    var row=new Entry {Length=reader.ReadInt64(),Stamp=reader.ReadInt64(),Offset=reader.ReadInt64(),
                        SkipTail=reader.ReadBoolean(),Model=reader.ReadByte()};
                    if(row.Length<0||row.Offset<0||row.Offset>row.Length||row.Model>=Prices.Length)throw new InvalidDataException();
                    if(reader.ReadBoolean()){
                        row.Last=new long[10];
                        for(int n=0;n<10;n++)row.Last[n]=reader.ReadInt64();
                    }
                    int days=reader.ReadInt32();
                    if(days<0||days>40000)throw new InvalidDataException();
                    for(int d=0;d<days;d++){
                        long date=reader.ReadInt64();
                        if(date<0||date>DateTime.MaxValue.Ticks||date%TimeSpan.TicksPerDay!=0)throw new InvalidDataException();
                        row.Days.Add(date,ReadPeriod(reader));
                    }
                    if(entries==null)rollover.Include(row,now.Date);
                    else entries.Add(key,row);
                }
                return entries==null?rollover:summary;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}catch(ArgumentException){}
        if(entries!=null)entries.Clear();
        return null;
    }
    static void Store(string path,string home,Snapshot summary,Dictionary<string,Entry> entries){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var writer=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))){
                writer.Write(CacheVersion);writer.Write(HomeKey(home));
                writer.Write(summary.At.Ticks);writer.Write(summary.Partial);
                WritePeriod(writer,summary.Day);WritePeriod(writer,summary.Week);
                WritePeriod(writer,summary.Month);WritePeriod(writer,summary.Total);
                writer.Write(entries.Count);
                foreach(var item in entries){
                    var row=item.Value;
                    writer.Write(Convert.FromBase64String(item.Key));
                    writer.Write(row.Length);writer.Write(row.Stamp);writer.Write(row.Offset);
                    writer.Write(row.SkipTail);writer.Write((byte)row.Model);
                    writer.Write(row.Last!=null);
                    if(row.Last!=null)foreach(long counter in row.Last)writer.Write(counter);
                    writer.Write(row.Days.Count);
                    foreach(var day in row.Days){writer.Write(day.Key);WritePeriod(writer,day.Value);}
                }
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    static void Gather(DirectoryInfo folder,List<FileInfo> files,Snapshot result,int depth){
        try{
            if(depth>12||(folder.Attributes&FileAttributes.ReparsePoint)!=0){result.Partial=true;return;}
            foreach(var info in folder.GetFileSystemInfos()){
                if((info.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                if(info is DirectoryInfo)Gather((DirectoryInfo)info,files,result,depth+1);
                else if(info.Extension.Equals(".jsonl",StringComparison.OrdinalIgnoreCase))files.Add((FileInfo)info);
            }
        }catch(DirectoryNotFoundException){}catch(IOException){result.Partial=true;}catch(UnauthorizedAccessException){result.Partial=true;}
    }
    internal static Snapshot ReadCached(){
        if(Shell.StudioTesting)return null;
        return CachedAt(Home(),CachePath,DateTime.Now);
    }
    internal static Snapshot CachedAt(string home,string path,DateTime now){
        var saved=Load(path,home,now,null);
        return saved!=null&&saved.Total.Tokens>0?saved:null;
    }
    // Called on the popup's worker thread. The callback runs on that same
    // thread and receives a copy, never a mutable in-progress accumulator.
    internal static Snapshot Read(Action<Snapshot> progress=null){
        if(Shell.StudioTesting)return null;
        return ReadAt(Home(),CachePath,DateTime.Now,progress);
    }
    internal static Snapshot ReadAt(string home,string path,DateTime now,Action<Snapshot> progress=null){
        var result=new Snapshot {At=now};
        var files=new List<FileInfo>();
        foreach(string name in new[]{"sessions","archived_sessions"}){
            var folder=new DirectoryInfo(Path.Combine(home,name));
            if(folder.Exists)Gather(folder,files,result,0);
        }
        files.Sort((a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
        var old=new Dictionary<string,Entry>();
        var current=new Dictionary<string,Entry>();
        var saved=Load(path,home,now,old);
        // Keep the previous complete total visible while refreshing it.
        if(saved!=null&&saved.Total.Tokens>0)progress=null;
        byte[] buffer=null;
        var timer=Stopwatch.StartNew();
        long next=0;
        bool changed=false;
        try{
            foreach(var file in files){
                try{
                    string key=Convert.ToBase64String(Key(file.FullName.ToUpperInvariant()+"\n"+
                        file.CreationTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)));
                    Entry row;
                    if(!old.TryGetValue(key,out row)||file.Length!=row.Length||file.LastWriteTimeUtc.Ticks!=row.Stamp){
                        // Codex appends to existing sessions. Truncation or a
                        // changed equal-length file requires a fresh scan.
                        if(row==null||file.Length<=row.Length||file.LastWriteTimeUtc.Ticks<row.Stamp)row=new Entry();
                        if(buffer==null)buffer=new byte[256*1024];
                        row.Scan(file,buffer);
                        changed=true;
                    }
                    current.Add(key,row);
                    result.Include(row,now.Date);
                }catch(IOException){result.Partial=true;}catch(UnauthorizedAccessException){result.Partial=true;}
                if(progress!=null&&result.Total.Tokens>0&&timer.ElapsedMilliseconds>=next&&current.Count<files.Count){
                    progress(result.Preview());
                    next=timer.ElapsedMilliseconds+200;
                }
            }
        }finally{if(buffer!=null)Array.Clear(buffer,0,buffer.Length);}
        if(changed||current.Count!=old.Count||result.Partial||
           (saved!=null&&(saved.Partial||saved.At.Date!=now.Date)))Store(path,home,result,current);
        return result.Total.Tokens>0?result:null;
    }
}
