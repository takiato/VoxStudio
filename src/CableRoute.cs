using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// A WinMM product name is truncated to 31 characters and its index may
// change at hotplug. Resolve the endpoint ID before opening either backend.
internal sealed record CableRoute(int Index,string Id) {
    const uint QueryId=0x0800+17, QuerySize=0x0800+18; // mmddk.h
    [DllImport("winmm.dll",EntryPoint="waveOutMessage",ExactSpelling=true)]
    static extern uint Message(nint device,uint message,nint data,nuint bytes);
    static string EndpointId(int index){
        if(index<0)return null;
        var buffer=Marshal.AllocHGlobal(sizeof(int));
        try{
            if(Message(index,QuerySize,buffer,0)!=0)return null;
            int size=Marshal.ReadInt32(buffer);
            if(size is <4 or >65536||size%2!=0)return null;
            buffer=Marshal.ReAllocHGlobal(buffer,size);
            if(Message(index,QueryId,buffer,(nuint)size)!=0)return null;
            return Marshal.PtrToStringUni(buffer,size/2).TrimEnd('\0');
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    static bool BaseCable(string name,string driver)=>name!=null&&driver!=null&&
        (name.Equals("CABLE Input",StringComparison.OrdinalIgnoreCase)||
         name.StartsWith("CABLE Input (",StringComparison.OrdinalIgnoreCase))&&
        Regex.IsMatch(driver,@"^(?:[0-9]+- )?VB-Audio Virtual Cable$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool IsCable(MMDevice device)=>device.State==DeviceState.Active&&device.DataFlow==DataFlow.Render&&
        BaseCable(device.FriendlyName,device.DeviceFriendlyName);
    internal bool Matches(string id)=>!string.IsNullOrEmpty(id)&&string.Equals(Id,id,StringComparison.OrdinalIgnoreCase);
    internal static CableRoute Find(){
        using var devices=new MMDeviceEnumerator();
        CableRoute found=null;
        for(int i=0;i<WaveOut.DeviceCount;i++){
            try{
                if(!WaveOut.GetCapabilities(i).ProductName.StartsWith("CABLE Input",StringComparison.OrdinalIgnoreCase))continue;
                string id=EndpointId(i);
                if(string.IsNullOrEmpty(id))continue;
                using var device=devices.GetDevice(id);
                if(!IsCable(device))continue;
                if(found!=null&&!found.Matches(id))return null;
                found=new CableRoute(i,id);
            }catch(Exception){continue;} // Device disappeared while enumerating.
        }
        return found;
    }
    internal void CheckIndex(){
        if(!Matches(EndpointId(Index)))throw new InvalidOperationException("VB-CABLE endpoint changed");
    }
    internal MMDevice Open(){
        CheckIndex();
        using var devices=new MMDeviceEnumerator();
        var device=devices.GetDevice(Id);
        try{
            if(Matches(device.ID)&&IsCable(device))return device;
            throw new InvalidOperationException("VB-CABLE unavailable");
        }catch{device.Dispose();throw;}
    }
    internal static void Verify(){
        const string cable="CABLE Input (VB-Audio Virtual Cable)",other="CABLE Input (VB-Audio Virtual Cable 2)";
        var pinned=new CableRoute(1,"cable-id");
        if(!other.StartsWith(cable[..31],StringComparison.Ordinal)||
           BaseCable("CABLE Input (USB Audio)","USB Audio")||BaseCable(other,"VB-Audio Virtual Cable 2")||
           BaseCable("CABLE Input (Realtek)","Realtek")||BaseCable("CABLE Output","VB-Audio Virtual Cable")||
           !BaseCable(cable,"VB-Audio Virtual Cable")||!BaseCable("CABLE Input (2- VB-Audio Virtual Cable)","2- VB-Audio Virtual Cable")||
           pinned.Matches(null)||pinned.Matches("replacement-id")||!pinned.Matches("cable-id"))
            throw new InvalidDataException("Ambiguous cable or stale WinMM index");
    }
}
