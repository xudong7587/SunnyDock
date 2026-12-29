using System;
using System.Threading;

// One workspace per generated sheet. Only the three new candidates go through
// this filter, never an original app icon, a saved theme or the reference art.
internal sealed class GeneratedIcon {
    const int Core=243,Far=6;
    readonly int[] distance,queue;

    internal GeneratedIcon(int width,int height){
        distance=new int[width*height];queue=new int[width*height];
    }
    void Visit(byte[] pixels,int i,ref int count){
        if(distance[i]!=0||pixels[4*i+3]>=Core)return;
        distance[i]=Far;
        queue[count++]=i;
    }
    void Flood(byte[] pixels,int w,int n,int first,ref int count){
        for(int j=first;j<count;j++){
            int i=queue[j],x=i%w;
            if(x>0)Visit(pixels,i-1,ref count);
            if(x+1<w)Visit(pixels,i+1,ref count);
            if(i>=w)Visit(pixels,i-w,ref count);
            if(i+w<n)Visit(pixels,i+w,ref count);
        }
    }
    void Measure(int w,int n){
        // Clamped Manhattan distance to artwork. Isolate the antialiasing
        // band from the background samples used to estimate the matte.
        for(int i=0;i<n;i++){
            if(distance[i]==0)continue;
            if(i%w!=0)distance[i]=Math.Min(distance[i],distance[i-1]+1);
            if(i>=w)distance[i]=Math.Min(distance[i],distance[i-w]+1);
        }
        for(int i=n-1;i>=0;i--){
            if(distance[i]==0)continue;
            if(i%w!=w-1)distance[i]=Math.Min(distance[i],distance[i+1]+1);
            if(i+w<n)distance[i]=Math.Min(distance[i],distance[i+w]+1);
        }
    }
    int Exterior(byte[] pixels,int w,int h){
        int count=0,n=w*h;
        for(int x=0;x<w;x++){
            Visit(pixels,x,ref count);Visit(pixels,n-w+x,ref count);
        }
        for(int i=0;i<n;i+=w){
            Visit(pixels,i,ref count);Visit(pixels,i+w-1,ref count);
        }
        Flood(pixels,w,n,0,ref count);
        Measure(w,n);
        return count;
    }

    // A closed outline can surround glass or a real cutout (e.g. a handle).
    // Only extend a detected exterior matte into a hole when it is very
    // faint and similarly coloured, or strongly white on both sides.
    int Cutouts(byte[] data,int w,int n,int count,long blue,long green,long red,long opacity){
        int start=count;
        for(int i=0;i<n;i++){
            if(distance[i]!=0||data[4*i+3]>=Core)continue;
            int first=count;
            Visit(data,i,ref count);
            Flood(data,w,n,first,ref count);
            int samples=0,white=0;
            long b=0,g=0,r=0,alpha=0;
            for(int j=first;j<count;j++){
                int p=4*queue[j];
                if(data[p+3]<12)continue;
                samples++;
                b+=data[p];g+=data[p+1];r+=data[p+2];alpha+=data[p+3];
                if(Math.Min(data[p],Math.Min(data[p+1],data[p+2]))>210)white++;
            }
            if(samples>=Math.Max(36,n/1600)&&Math.Abs(b/samples-blue)<36&&
                Math.Abs(g/samples-green)<36&&Math.Abs(r/samples-red)<36&&
                (alpha/samples<65||
                 (blue+green+red>690&&white*10L>samples*9L&&alpha/samples<Math.Min(195,opacity+68))))continue;
            while(count>first)distance[queue[--count]]=-1;
        }
        for(int i=0;i<n;i++)if(distance[i]<0)distance[i]=0;
        if(count>start)Measure(w,n);
        return count;
    }

    internal void Clean(byte[] data,int w,int h,CancellationToken cancel){
        int n=w*h,solid=0,soft=0;
        for(int p=3;p<4*n;p+=4){
            if(data[p]>=Core)solid++;
            else if(data[p]>=12)soft++;
        }
        cancel.ThrowIfCancellationRequested();
        Array.Clear(distance,0,n);
        int minimum=Math.Max(64,n/400);
        if(solid>n/50&&soft>minimum){
            int count=Exterior(data,w,h);
            int samples=0,pale=0,dense=0,faint=0;
            long blue=0,green=0,red=0,alpha=0;
            for(int j=0;j<count;j++){
                int i=queue[j],p=4*i;
                if(distance[i]<Far||data[p+3]<12)continue;
                samples++;
                if(Math.Min(data[p],Math.Min(data[p+1],data[p+2]))>=175)pale++;
                if(data[p+3]>=145)dense++;
                if(data[p+3]<72)faint++;
                blue+=data[p];green+=data[p+1];red+=data[p+2];
                alpha+=data[p+3];
            }
            // Genuine soft shadows tend to be dark and local. Suppress a
            // broad pale matte even when its opacity exceeds half the range.
            long light=blue+green+red;
            bool tint=(faint*10>samples*9&&light>=samples*450L)||
                      (samples>n/60&&light>=samples*510L);
            if(samples>minimum&&(pale*2>=samples||tint)){
                bool bright=dense*100>=samples&&pale*4>samples*3;
                count=Cutouts(data,w,n,count,blue/samples,green/samples,red/samples,alpha/samples);
                for(int j=0;j<count;j++){
                    if((j&16383)==0)cancel.ThrowIfCancellationRequested();
                    int i=queue[j];
                    if(distance[i]<4&&data[4*i+3]>0)Refine(data,w,h,i,bright);
                }
                // Leave all samples intact until every edge has read them.
                for(int j=0;j<count;j++){
                    int i=queue[j],p=i*4;
                    if(distance[i]<4)continue;
                    // Detached translucent details can float in front of a
                    // white veil. Retain clearly distinct ink and shadows.
                    if(pale*4>samples*3&&data[p+3]>=64&&
                        Math.Min(data[p],Math.Min(data[p+1],data[p+2]))<135)continue;
                    data[p+3]=0;
                }
            }
            Array.Clear(distance,0,n);
        }
        cancel.ThrowIfCancellationRequested();
        IconFrame.RemoveDebris(data,w,h,12,distance,queue);
    }

    static double Unit(double x){return Math.Max(0,Math.Min(1,x));}
    void Refine(byte[] data,int w,int h,int i,bool bright){
        int x=i%w,y=i/w,p=4*i;
        double sum=0,weight=0;
        int blue=0,green=0,red=0,opaque=0;
        for(int yy=Math.Max(0,y-5);yy<=Math.Min(h-1,y+5);yy++)
        for(int xx=Math.Max(0,x-5);xx<=Math.Min(w-1,x+5);xx++){
            int j=yy*w+xx,k=j*4,r=(xx-x)*(xx-x)+(yy-y)*(yy-y);
            if(r>27||r==0)continue;
            if(distance[j]>=4){
                double t=1.0/r;sum+=data[k+3]*t;weight+=t;
            }else if(bright&&distance[j]==0&&data[k+3]>=Core&&r<=17){
                blue+=data[k];green+=data[k+1];red+=data[k+2];opaque++;
            }
        }
        if(weight==0)return; // narrow gap without a reliable matte sample
        double bg=Math.Min(235,sum/weight);
        if(bg<6)return; // ordinary fractional coverage
        double floor=bg+Math.Min(12,Math.Max(4,(245-bg)*.1));
        if(bright&&bg>150&&opaque>0){
            double lum=(data[p]+data[p+1]+data[p+2])/3.0;
            double core=(blue+green+red)/(3.0*opaque);
            // A bright fringe beside a dark edge is contaminated by the
            // matte. Borrow only from the adjacent solid side of the edge.
            double f=Unit((lum-core-18)/60)*Unit((lum-193)/47);
            if(f>0){
                floor=Math.Max(floor,191+f*50);
                data[p]=(byte)Math.Round(data[p]*(1-f)+f*blue/opaque);
                data[p+1]=(byte)Math.Round(data[p+1]*(1-f)+f*green/opaque);
                data[p+2]=(byte)Math.Round(data[p+2]*(1-f)+f*red/opaque);
            }
        }
        double alpha=Unit((data[p+3]-floor)/(248-floor));
        if(distance[i]==3)alpha*=.4;
        data[p+3]=(byte)Math.Round(252*alpha);
    }
}
