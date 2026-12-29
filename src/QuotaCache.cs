using System;
using System.Globalization;
using System.IO;
using System.Text;

// A single account-free snapshot for the native icon, usage flyout and
// settings. The first three fields are compatible with older installations.
internal static class QuotaCache {
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static string FileName {get{return Path.Combine(Shell.Dir,"native-quota.txt");}}
    internal static void Clear(){File.Delete(FileName);}
    internal static bool Publish(QuotaFace.Sample sample){
        if(!Looks.data.codexBound||sample==null||(sample.Weekly<0&&sample.Session<0))return false;
        long end=sample.Reset==default(DateTime)?0:new DateTimeOffset(sample.Reset).ToUnixTimeSeconds();
        if(end!=0&&sample.Reset.ToUniversalTime()<=DateTime.UtcNow)return false;
        var value=String.Format(Inv,"{0}|{1}|{2}|{3}",sample.Weekly,
            QuotaFace.Countdown(sample.Reset,DateTime.Now),sample.Session,end);
        LocalStudio.Write(FileName,Encoding.UTF8.GetBytes(value));
        return true;
    }
    static int Percent(string value){
        int n;
        return int.TryParse(value,NumberStyles.Integer,Inv,out n)&&n>=0&&n<=100?n:-1;
    }
    internal static QuotaFace.Sample Read(){
        DateTime last;
        return Read(out last);
    }
    internal static QuotaFace.Sample Read(out DateTime last){
        last=default(DateTime);
        if(!Looks.data.codexBound)return null;
        try{
            var file=new FileInfo(FileName);
            if(!file.Exists||file.Length>128)return null;
            var now=DateTime.UtcNow;
            var age=now-file.LastWriteTimeUtc;
            if(age<TimeSpan.Zero)return null;
            var parts=File.ReadAllText(file.FullName).Trim().Split('|');
            if(parts.Length<2)return null;
            var sample=new QuotaFace.Sample{Weekly=Percent(parts[0]),At=file.LastWriteTime};
            if(parts.Length>=3)sample.Session=Percent(parts[2]);
            if(sample.Weekly<0&&sample.Session<0)return null;
            if(parts.Length>=4){
                long reset;
                if(!long.TryParse(parts[3],NumberStyles.None,Inv,out reset)||reset>=253402300799)return null;
                if(reset>0){
                    var deadline=DateTimeOffset.FromUnixTimeSeconds(reset);
                    sample.Reset=deadline.LocalDateTime;
                }
            }
            // The timestamp is still meaningful when the numbers are too
            // old to show, including after a weekly reset.
            last=sample.At;
            if(age>=TimeSpan.FromSeconds(630)||
                (sample.Reset!=default(DateTime)&&sample.Reset.ToUniversalTime()<=now))return null;
            return sample;
        }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
    }
}
