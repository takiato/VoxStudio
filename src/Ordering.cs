using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

public partial class VoxWindow {
    Button[] factoryButtons;
    static IEnumerable<T> Ordered<T>(IEnumerable<T> items,List<string> order,Func<T,string> key){
        if(order.Count==0)return items;
        var map=new Dictionary<string,int>();
        foreach(string id in order)if(id!=null)map.TryAdd(id,map.Count);
        return items.OrderBy(x=>map.TryGetValue(key(x),out int index)?index:int.MaxValue);
    }
    void SetupOrder(){
        factoryButtons=Cards.Children.Cast<Button>().OrderBy(b=>TagInt(b)).ToArray();
        ArrangeButtons(Cards,comm.Factory);ArrangeButtons(SideRail,comm.Rail);
    }
    int VoiceRow(int index)=>Cards.Children.IndexOf(factoryButtons[index])/4;
    void ArrangeButtons(Panel panel,List<string> order){
        var list=Ordered(panel.Children.Cast<Button>(),order,b=>b.Tag.ToString()).ToArray();
        panel.Children.Clear();
        foreach(var b in list){
            panel.Children.Add(b);
            EnableSwap(b,panel,(a,z)=>{
                int first=panel.Children.IndexOf(a),second=panel.Children.IndexOf(z);
                if(first<0||second<0)return;
                if(first>second)(first,second)=(second,first);
                var left=panel.Children[first];var right=panel.Children[second];
                panel.Children.RemoveAt(second);panel.Children.RemoveAt(first);
                panel.Children.Insert(first,right);panel.Children.Insert(second,left);
                order.Clear();order.AddRange(panel.Children.Cast<Button>().Select(t=>t.Tag.ToString()));
                if(panel==Cards)ShowRow(rowIndex,false);
            });
        }
    }
    void EnableSwap(Button button,Panel area,Action<Button,Button> swap){
        Point? origin=null;
        bool moving=false;
        void Reset(){
            origin=null;moving=false;button.ClearValue(CursorProperty);button.ClearValue(OpacityProperty);
        }
        button.PreviewMouseLeftButtonDown+=(_,e)=>origin=e.GetPosition(area);
        button.LostMouseCapture+=(_,_)=>Reset();
        button.PreviewMouseMove+=(_,e)=>{
            if(origin==null||e.LeftButton!=MouseButtonState.Pressed||!button.IsMouseCaptured)return;
            if((origin.Value-e.GetPosition(area)).Length<=8)return;
            moving=true;button.Cursor=Cursors.SizeAll;button.Opacity=.55;
        };
        button.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(!moving){origin=null;return;}
            e.Handled=true;
            var hit=area.InputHitTest(e.GetPosition(area)) as DependencyObject;
            while(hit is Visual&&hit!=area&&hit is not Button)hit=VisualTreeHelper.GetParent(hit);
            button.ReleaseMouseCapture();Reset();
            if(hit is not Button target||target==button||!target.IsDescendantOf(area))return;
            swap(button,target);SavePrefs();
        };
    }
    static void SwapEntries<T>(List<T> items,T from,T to){
        int a=items.IndexOf(from),b=items.IndexOf(to);
        if(a>=0&&b>=0)(items[a],items[b])=(items[b],items[a]);
    }
    void SwapSounds(Button from,Button to){
        if(from.Tag is not Clip a||to.Tag is not Clip b)return;
        SwapEntries(clips,a,b);RenderPads();
    }
    void SwapUsers(Button from,Button to){
        if(from.Tag is not Profile a||to.Tag is not Profile b)return;
        SwapEntries(prefs.Library,a,b);RenderCards();
        if(Streaming&&active!=null){SetVoiceTitle(PublicName(active));BindLabels();}
    }
    void PinOrder(bool sounds,string id,bool pinned){
        var order=sounds?comm.ClipOrder:comm.VoiceOrder;
        var items=SlotList(sounds).Select(s=>s.Voice??s.Track.Id).Where(k=>k!=id).ToList();
        if(pinned)items.Insert(0,id);
        else {
            var starred=sounds?clips.Where(c=>c.Star).Select(c=>c.Id).ToHashSet():six.Favorites.ToHashSet();
            int after=items.FindLastIndex(k=>starred.Contains(k))+1;
            items.Insert(Math.Min(items.Count,Math.Max(after,1)),id);
        }
        order.Clear();order.AddRange(items);
    }
    void SwapSectors(Ring ring,int a,int b){
        if(a==b||a<0||b<0||a>=ring.Items.Count||b>=ring.Items.Count)return;
        (ring.Items[a],ring.Items[b])=(ring.Items[b],ring.Items[a]);
        var order=ring.Sounds?comm.ClipOrder:comm.VoiceOrder;
        order.Clear();order.AddRange(ring.Items.Select(v=>v.Voice??v.Track.Id));
        if(!ring.Sounds)order.AddRange(Studio.Hidden.Where(id=>!order.Contains(id)));
        DisplayRing();SavePrefs();
    }
}
