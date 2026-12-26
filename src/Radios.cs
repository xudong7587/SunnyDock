using System;
using System.Threading.Tasks;
using Windows.Devices.Radios;
using Windows.Foundation;

public static class DockRadio {
    static Task<T> Wait<T>(IAsyncOperation<T> op){
        var source=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        op.Completed=delegate(IAsyncOperation<T> sender,AsyncStatus status){
            try{source.TrySetResult(sender.GetResults());}
            catch(Exception ex){source.TrySetException(ex);}
        };
        return source.Task;
    }
    // Reading the panel must never prompt for consent or change a radio.
    public static Task<int> Read(bool wifi){return Run(wifi,null);}
    public static Task<int> Set(bool wifi,bool on){return Run(wifi,on);}

    static async Task<int> Run(bool wifi,bool? requested){
        try{
            var kind=wifi?RadioKind.WiFi:RadioKind.Bluetooth;
            var radios=await Wait(Radio.GetRadiosAsync());
            int state=-1;
            foreach(var r in radios){
                if(r.Kind!=kind)continue;
                if(r.State==RadioState.On)state=1;
                else if(r.State==RadioState.Off&&state<0)state=0;
            }
            if(!requested.HasValue||state<0||state==(requested.Value?1:0))return state;
            // This branch is reached only for an explicit click. Keep it on
            // the UI synchronization context, as required by WinRT.
            if(await Wait(Radio.RequestAccessAsync())!=RadioAccessStatus.Allowed)return -1;
            RadioState target=requested.Value?RadioState.On:RadioState.Off;
            foreach(var r in radios){
                if(r.Kind!=kind||r.State==target)continue;
                if(r.State!=RadioState.On&&r.State!=RadioState.Off)continue;
                if(await Wait(r.SetStateAsync(target))!=RadioAccessStatus.Allowed)return -1;
                for(int i=0;i<16&&r.State!=target;i++)await Task.Delay(90);
                if(r.State!=target)return -1;
                if(requested.Value)break;
            }
            return await Read(wifi);
        }catch{return -1;}
    }
}
