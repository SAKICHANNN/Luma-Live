using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Shell {
    readonly SemaphoreSlim inlineDecoder=new(1,1);
    CancellationTokenSource inlineSession;
    InlineAudio inlineSound;
    System.Windows.Controls.Button proPlaybackOwner;
    void SetupInline(){
        Deactivated+=(_,_)=>StopInline();
        Closing+=(_,_)=>StopInline();
        MainArea.IsEnabledChanged+=(_,e)=>{if(e.NewValue is false && proPlaybackOwner!=null)StopInline();};
        Professional.IsVisibleChanged+=(_,e)=>{if(e.NewValue is false && proPlaybackOwner!=null)StopInline();};
        EasyRoot.IsVisibleChanged+=(_,args)=>{if(args.NewValue is false)StopInline();};
        InlineButton("▶   播放实况","播放实况");
    }
    void InlineButton(string text,string label){
        EasyPlay.Content=text;
        AutomationProperties.SetName(EasyPlay,label);
    }
    void StopInline(){
        var session=inlineSession;
        if(session==null)return;
        inlineSession=null;
        session.Cancel();
        inlineSound?.Dispose();inlineSound=null;
        if(proPlaybackOwner is {} owner){
            proPlaybackOwner=null;
            bool focus=ProStop.IsKeyboardFocusWithin;
            ProMotionStage.Visibility=Visibility.Collapsed;
            ProMovingImage.Source=null;
            ProMovingImage.LayoutTransform=System.Windows.Media.Transform.Identity;
            ProMotionProgress.ScaleX=0;
            ProStill.Visibility=Visibility.Visible;
            if(focus && owner.IsVisible && owner.IsEnabled && IsActive)owner.Focus();
        }
        MotionStage.Visibility=MotionRail.Visibility=Visibility.Collapsed;
        MovingImage.Source=null;
        MovingImage.LayoutTransform=System.Windows.Media.Transform.Identity;
        MotionProgress.ScaleX=0;
        InlineButton("▶   播放实况","播放实况");
    }

    sealed class InlineSourceException:IOException {}
    async Task<InlineMovie> LoadInline(Photo photo,bool saved,bool secondary,CancellationToken token){
        await inlineDecoder.WaitAsync(token);
        try{
            return await Task.Run(async ()=>{
                token.ThrowIfCancellationRequested();
                string hash=saved?photo.copy?.Digest:photo.hash;
                int count=saved?photo.bytes:photo.size;
                int primary=saved?photo.resultPrimary:photo.sizes[0];
                if(saved && (photo.copy==null || photo.copy.FileName!=photo.result))throw new InlineSourceException();
                byte[] video;
                try{
                    using var stream=saved?photo.copy.OpenVerified():File.OpenRead(photo.path);
                    video=secondary?InlineMovie.ReadSecondary(stream,count,primary,hash,saved?0:photo.sizes[3],token):
                                    InlineMovie.ReadVideo(stream,count,primary,hash,token);
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                    throw new InlineSourceException();
                }
                token.ThrowIfCancellationRequested();
                return await (secondary?InlineMovie.DecodeSecondary(video,token):InlineMovie.Decode(video,token)).ConfigureAwait(false);
            },token);
        }finally{inlineDecoder.Release();}
    }
    static void DrawMotion(WriteableBitmap view,InlineMovie clip,int frame){
        view.WritePixels(new Int32Rect(0,0,clip.Width,clip.Height),
                         clip.Frames[frame],clip.Width*4,0);
    }
    static InlineAudio SoundFor(byte[] pcm,CancellationToken token){
#if DEBUG
        // Debug window checks must never open or modify an audio device.
        return null;
#else
        return InlineAudio.TryPlay(pcm,token);
#endif
    }
    // Some drivers report the same cursor for many frames or stop before the last video frame.
    // Accept a fresh cursor near wall time, then keep advancing from it through any gaps.
    internal sealed class PlaybackClock {
        int cursor,measured,position;
        internal int At(int elapsed,int audio){
            if(audio>cursor && Math.Abs((long)elapsed-audio)<160){
                cursor=audio;
                measured=elapsed;
            }
            long candidate=cursor+(long)elapsed-measured;
            return position=(int)Math.Clamp(candidate,position,int.MaxValue);
        }
    }
    bool CanPlayProfessional=>!SimpleMode && !busy && MainArea.IsEnabled &&
        !Picking && !Retrying && !Comparing && Curtain.Visibility!=Visibility.Visible;
    Task PlayInline()=>PlayMotion(false,false);
    async Task PlayMotion(bool professional,bool secondary){
        if(inlineSession!=null){StopInline();return;}
        Photo photo=professional?Current:SimplePhoto;
        if(photo==null || photo.hash=="" || photo.sizes?.Length!=4 || (secondary && (!professional || photo.videos!=2)))return;
        if(professional?!CanPlayProfessional:!CanChange || !EngineReady())return;
        bool IsCopy()=>professional?photo.result!="":step==SimpleStep.Finished;
        bool saved=IsCopy();
        using var session=new CancellationTokenSource();
        inlineSession=session;
        var token=session.Token;
        int epoch=imageEpoch;
        bool CurrentSession()=>inlineSession==session && !token.IsCancellationRequested && IsCopy()==saved &&
            (professional?CanPlayProfessional && photo==Current:CanChange && photo==SimplePhoto && epoch==imageEpoch);
        var canvas=professional?ProMovingImage:MovingImage;
        var progress=professional?ProMotionProgress:MotionProgress;
        void Control(string text,string label){
            if(professional){
                ProStop.Content=text;
                AutomationProperties.SetName(ProStop,label);
            }else InlineButton(text,label);
        }
        Control("正在打开…","正在打开，点按取消");
        if(professional){
            var trigger=secondary?Second:Play;
            bool focus=trigger.IsKeyboardFocusWithin;
            proPlaybackOwner=trigger;
            ProStill.Visibility=Visibility.Hidden;
            ProMotionStage.Visibility=Visibility.Visible;
            if(focus)ProStop.Focus();
        }
        try{
            var clip=await LoadInline(photo,saved,secondary,token);
            if(!CurrentSession())return;
            var surface=new WriteableBitmap(clip.Width,clip.Height,96,96,PixelFormats.Bgra32,null);
            DrawMotion(surface,clip,0);
            canvas.LayoutTransform=clip.Rotation==0?System.Windows.Media.Transform.Identity:new RotateTransform(clip.Rotation);
            canvas.Source=surface;
            if(!professional)MotionStage.Visibility=MotionRail.Visibility=Visibility.Visible;
            progress.ScaleX=0;
            Control("■   停止播放","停止播放");
            using var sound=secondary?null:await Task.Run(()=>SoundFor(clip.Pcm,token),token);
            if(!CurrentSession())return;
            inlineSound=sound;
            if(secondary)Control("■   停止副视频","副视频无声，停止播放");
            else if(sound==null)Control("■   停止 · 无声预览","无声预览，停止播放");
            var clock=Stopwatch.StartNew();
            var timeline=new PlaybackClock();
            int frame=0;
            int total=Math.Max(clip.Millis,(clip.Pcm.Length+31)/32);
            while(CurrentSession()){
                int elapsed=(int)Math.Min(clock.ElapsedMilliseconds,int.MaxValue);
                int position=timeline.At(elapsed,sound?.PositionMs??-1);
                if(position>=total || elapsed>=total+160)break;
                int index=clip.FrameAt(position);
                if(index!=frame){DrawMotion(surface,clip,index);frame=index;}
                progress.ScaleX=Math.Clamp((double)position/total,0,1);
                await Task.Delay(13,token);
            }
            if(CurrentSession()){
                if(frame<clip.Frames.Length-1)DrawMotion(surface,clip,clip.Frames.Length-1);
                progress.ScaleX=1;
            }
            while(CurrentSession() && sound!=null && !sound.IsComplete && clock.ElapsedMilliseconds<total+500)
                await Task.Delay(13,token);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){
            if(!CurrentSession())return;
            StopInline();
            string title=ex is InlineSourceException?(saved?"无法核对副本":"无法核对照片"):"暂时无法播放";
            string detail=ex is InlineSourceException?(saved?"请检查副本是否已移动、删除或修改。":"请确认照片仍在原位置，再重新选择。"):
                secondary?"请在 OPPO 相册里查看，原片没有改变。":"请在 OPPO 相册里检查实况和声音，原片没有改变。";
            if(professional)Say(title+"，"+detail);
            else Explain(title,detail,EasyPlay);
        }finally{
            if(inlineSession==session)StopInline();
        }
    }
    async void EasyPlayClick(object sender,RoutedEventArgs e)=>await PlayInline();
    async void PlayClip(object sender,RoutedEventArgs e)=>await PlayMotion(true,sender==Second);
    void EndPlayback(object sender,RoutedEventArgs e)=>StopInline();
}
