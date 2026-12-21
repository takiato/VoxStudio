using NAudio.CoreAudioApi;

public partial class VoxWindow {
    // Core Audio EndpointFormFactor values from mmdeviceapi.h.
    const uint Headphones=3,Headset=5;

    static bool IsGuideHeadset(object form,string name,string driver){
        uint kind=form switch {uint v=>v,int v when v>=0=>(uint)v,_=>uint.MaxValue};
        if(kind!=Headphones&&kind!=Headset||string.IsNullOrWhiteSpace(name))return false;
        string label=name+" "+driver;
        foreach(string marker in new[]{"cable","vb-audio","voicemeeter","sonar","broadcast","wave link","blackhole","vb audio","virtual","loopback","виртуал","stereo mix"})
            if(label.Contains(marker,StringComparison.OrdinalIgnoreCase))return false;
        return true;
    }

    // Caller owns this exact endpoint and must dispose it after its WASAPI output.
    internal static MMDevice OpenGuideHeadphones(){
        using var devices=new MMDeviceEnumerator();
        var output=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        try{
            if(output.State!=DeviceState.Active||
               !IsGuideHeadset(output.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value,
                               output.FriendlyName,output.DeviceFriendlyName))
                throw new InvalidOperationException("Select physical headphones as the Windows playback endpoint.");
            return output;
        }catch{output.Dispose();throw;}
    }
}
