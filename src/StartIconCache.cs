using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// The resident Start process keeps the working set of the virtualized list.
// A catalog entry itself owns no image. Open controls keep their own image
// alive even when its entry leaves this cache.
internal static class StartIconCache {
    const int Capacity=112;
    sealed class Request {
        internal StartProgram App;
        internal string[] Assets;
        internal string ThemeKey;
        internal ImageSource Image;
        internal LinkedListNode<Request> Node;
        internal List<WeakReference<Border>> Targets;
        internal readonly TaskCompletionSource<bool> Done=
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Only this method runs on the shell STA. Resolve aliases beforehand
        // on the dispatcher and publish only frozen images back to it.
        internal void Decode(){
            for(int i=0;i<Assets.Length;i++){
                if(Assets[i]==null||Array.IndexOf(Assets,Assets[i])!=i)continue;
                var theme=IconStore.Load(Assets[i]);
                if(theme==null)continue;
                Image=theme;
                ThemeKey=i==0?App.MenuKey:i==1?App.EntryKey:App.Key;
                return;
            }
            if(String.Equals(App.Key,Shell.Exe,StringComparison.OrdinalIgnoreCase))return;
            Image=StartPrograms.ReadOriginal(App);
            if(Image is BitmapSource)Image=IconFrame.MenuOriginal((BitmapSource)Image);
        }
        internal FrameworkElement Draw(double size){
            if(ThemeKey!=null)return AppArtwork.Create(ThemeKey,Image,size,false,true);
            if(String.Equals(App.Key,Shell.Exe,StringComparison.OrdinalIgnoreCase))
                return AppArtwork.Create(App.Key,Settings.Logo,size,Looks.data.frames,true);
            if(Image==null)return App.Initial(size);
            return AppArtwork.Create(App.Key,Image,size,Looks.data.frames,false);
        }
    }

    static readonly Dictionary<StartProgram,Request> entries=new Dictionary<StartProgram,Request>();
    static readonly Queue<Request> recent=new Queue<Request>();
    static readonly LinkedList<Request> queue=new LinkedList<Request>();
    static bool running;
    static int revision=-1;

    internal static Task Preload(IEnumerable<string> keys){
        // DecodeFirstPage supplies favorites and the first alphabetical rows.
        var wanted=new HashSet<string>(keys,StringComparer.OrdinalIgnoreCase);
        var tasks=SunnyStart.CatalogPrograms.Where(p=>wanted.Contains(p.MenuKey))
            .Select(p=>Get(p,false).Done.Task).ToArray();
        return Task.WhenAll(tasks);
    }
    internal static FrameworkElement Icon(StartProgram app,double size){
        var request=Get(app,true);
        SunnyStart.PrefetchNeighbors();
        if(request.Done.Task.IsCompleted)return request.Draw(size);
        // Keep the final slot dimensions while jumping to uncached results.
        var tile=new Border{Width=size,Height=size,Child=app.Initial(size)};
        if(request.Targets==null)request.Targets=new List<WeakReference<Border>>();
        request.Targets.Add(new WeakReference<Border>(tile));
        return tile;
    }
    internal static void Nearby(StartProgram app){
        if(entries.ContainsKey(app))return;
        lock(queue)if(queue.Count>=Capacity)return;
        Get(app,false);
    }
    static Request Get(StartProgram app,bool visible){
        if(revision!=Looks.revision){
            revision=Looks.revision;
            lock(queue)queue.Clear();
            foreach(var pending in entries.Values)pending.Done.TrySetResult(false);
            entries.Clear();recent.Clear();
        }
        Request request;
        if(entries.TryGetValue(app,out request)){
            if(visible&&!request.Done.Task.IsCompleted)lock(queue){
                // A search result can overtake speculative work.
                if(request.Node!=null){
                    queue.Remove(request.Node);
                    queue.AddFirst(request.Node);
                }
            }
            return request;
        }
        request=new Request{App=app,Assets=new[]{IconStore.Asset(app.MenuKey),
            IconStore.Asset(app.EntryKey),IconStore.Asset(app.Key)}};
        entries.Add(app,request);
        lock(queue){
            request.Node=visible?queue.AddFirst(request):queue.AddLast(request);
            if(running)Monitor.Pulse(queue);
            else{
                var ui=Dispatcher.CurrentDispatcher;
                var thread=new Thread(delegate(){ReadQueue(ui);}){
                    Name="SunnyDock.StartIcons",IsBackground=true,Priority=ThreadPriority.BelowNormal};
                thread.SetApartmentState(ApartmentState.STA);
                running=true;thread.Start();
            }
        }
        return request;
    }
    static void ReadQueue(Dispatcher ui){
        while(true){
            Request request;
            lock(queue){
                // Reuse the same STA during scrolling, then release its
                // apartment and thread-local decoder scratch buffers.
                if(queue.Count==0)Monitor.Wait(queue,800);
                if(queue.Count==0||ui.HasShutdownStarted){running=false;return;}
                request=queue.First.Value;
                queue.RemoveFirst();request.Node=null;
            }
            try{request.Decode();}catch{}
            request.Assets=null;
            if(!ui.HasShutdownStarted)
                ui.BeginInvoke(DispatcherPriority.Input,new Action(delegate{Complete(request);}));
        }
    }
    static void Complete(Request request){
        if(request.Done.Task.IsCompleted)return;
        if(recent.Count>=Capacity)entries.Remove(recent.Dequeue().App);
        recent.Enqueue(request);
        request.Done.TrySetResult(true);
        if(request.Targets==null)return;
        foreach(var target in request.Targets){
            Border tile;
            if(!target.TryGetTarget(out tile))continue;
            // One malformed shell resource must not tear down the whole
            // process. Its slot already has a sized initial as a fallback.
            try{tile.Child=request.Draw(tile.Width);}catch{}
        }
        request.Targets=null;
    }
}

partial class SunnyStart {
    bool prefetchQueued;
    internal static void PrefetchNeighbors(){
        var menu=active;
        if(menu==null||menu.prefetchQueued||menu.preview)return;
        menu.prefetchQueued=true;
        menu.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            menu.prefetchQueued=false;
            if(active!=menu||menu.closing)return;
            // Use the realized rows of the current search/filter and zoom.
            // Queue one adjacent screen in either direction without building
            // any extra ListBox items or retaining detached visuals.
            var rows=menu.visibleRows;
            int first=rows.FindIndex(c=>c.Element!=null);
            if(first<0)return;
            int last=rows.FindLastIndex(c=>c.Element!=null);
            int count=Math.Min(48,last-first+1);
            for(int i=1;i<=count;i++){
                if(last+i<rows.Count)StartIconCache.Nearby(rows[last+i].Program);
                if(first>=i)StartIconCache.Nearby(rows[first-i].Program);
            }
        }));
    }
}
