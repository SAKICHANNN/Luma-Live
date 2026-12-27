using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luma;

// A single asynchronous waveOut buffer. No window messages, audio callbacks or volume controls.
internal sealed class InlineAudio : IDisposable {
    const int Rate=16000, BytesPerSecond=Rate*2;
    const uint Milliseconds=1, Samples=2, Bytes=4, Done=1;
    static readonly uint HeaderSize=(uint)Marshal.SizeOf<Header>();
    static readonly int FlagsOffset=(int)Marshal.OffsetOf<Header>(nameof(Header.Flags));
    readonly object sync=new();
    nint device, block;
    CancellationTokenRegistration registration;
    bool prepared, attempted, writerExited, stopped, sampling;
    int durationMs, last, position=-1;
    long sampledAt;
    InlineAudio(){}

    internal static InlineAudio TryPlay(byte[] pcm)=>TryPlay(pcm,CancellationToken.None);
    internal static InlineAudio TryPlay(byte[] pcm,CancellationToken cancel){
        if(cancel.IsCancellationRequested || pcm==null || pcm.Length==0 || (pcm.Length&1)!=0 ||
           pcm.Length>BytesPerSecond*10 || !OperatingSystem.IsWindows() || IntPtr.Size!=8)return null;
        var a=new InlineAudio{durationMs=(pcm.Length+31)/32};
        bool started=false;
        try{
            // WinMM owns the address, not just the data, through UnprepareHeader.
            a.block=Marshal.AllocHGlobal((int)HeaderSize+pcm.Length);
            var header=new Header{Data=a.block+(int)HeaderSize,Length=(uint)pcm.Length};
            Marshal.StructureToPtr(header,a.block,false);
            Marshal.Copy(pcm,0,header.Data,pcm.Length);
            var format=new Format{Tag=1,Channels=1,Rate=Rate,ByteRate=BytesPerSecond,Align=2,Bits=16};
            if(cancel.IsCancellationRequested ||
               WinMm.waveOutOpen(out var handle,uint.MaxValue,ref format,0,0,0)!=0 || handle==0)return null;
            a.device=handle;
            if(cancel.IsCancellationRequested || WinMm.waveOutPrepareHeader(handle,a.block,HeaderSize)!=0)return null;
            a.prepared=true;
            // Register before Write, including a cancellation racing with registration.
            // The callback never invokes a driver or waits for the submitting thread.
            a.registration=cancel.UnsafeRegister(static state=>{
                if(((WeakReference<InlineAudio>)state).TryGetTarget(out var audio))audio.Dispose();
            },new WeakReference<InlineAudio>(a));
            lock(a.sync){
                if(cancel.IsCancellationRequested || a.stopped)return null;
                a.attempted=true;
            }
            if(WinMm.waveOutWrite(handle,a.block,HeaderSize)!=0 || cancel.IsCancellationRequested)return null;
            started=true;
            return a;
        }catch(Exception){return null;}
        finally{
            lock(a.sync){a.writerExited=true;Monitor.PulseAll(a.sync);}
            if(!started)a.Dispose();
        }
    }

    // A reset can also set WHDR_DONE. A stopped instance never reports a natural end.
    internal bool IsComplete {
        get{
            lock(sync){
                return !stopped && (Marshal.ReadInt32(block,FlagsOffset)&Done)!=0;
            }
        }
    }

    // Only the worker enters WinMM. A busy or stale clock falls back to the caller's timer.
    internal int PositionMs {
        get{
            lock(sync){
                if(stopped)return -1;
                if(!sampling){
                    try{sampling=ThreadPool.UnsafeQueueUserWorkItem(static a=>a.Sample(),this,false);}
                    catch(Exception){sampling=false;}
                }
                return Environment.TickCount64-sampledAt<=100?position:-1;
            }
        }
    }
    void Sample(){
        uint ms=uint.MaxValue;
        try{
            lock(sync){if(stopped)return;}
            var time=new Time{Type=Samples};
            if(WinMm.waveOutGetPosition(device,ref time,12)==0)
                ms=time.Type switch{
                    Samples=>time.Value/16, Bytes=>time.Value/32,
                    Milliseconds=>time.Value, _=>uint.MaxValue
                };
        }catch(Exception){}
        finally{
            lock(sync){
                position=ms<=durationMs && ms>=last?last=(int)ms:-1;
                sampledAt=Environment.TickCount64;
                sampling=false;Monitor.PulseAll(sync);
            }
        }
    }

    public void Dispose(){
        lock(sync){
            if(stopped)return;
            stopped=true;
        }
        GC.SuppressFinalize(this);
        // A pool thread can be stuck in Write or GetPosition. Do not depend on it
        // to deliver the first reset. This worker is the sole owner of teardown.
        try{new Thread(Retire){IsBackground=true}.Start();}
        catch(Exception){
            try{ThreadPool.UnsafeQueueUserWorkItem(static a=>a.Retire(),this,false);}catch(Exception){}
        }
    }
    ~InlineAudio(){Dispose();}
    bool Reset(){
        try{return WinMm.waveOutReset(device)==0;}catch(Exception){return false;}
    }
    bool Release(ref bool reset){
        if(reset && Reset())reset=false;
        lock(sync){while(sampling)Monitor.Wait(sync);}
        try{
            if(prepared){
                if(WinMm.waveOutUnprepareHeader(device,block,HeaderSize)!=0)return false;
                prepared=reset=false;
            }
            if(block!=0){Marshal.FreeHGlobal(block);block=0;}
            if(device!=0 && WinMm.waveOutClose(device)!=0)return false;
            device=0;
            return true;
        }catch(Exception){return false;}
    }
    void Retire(){
        try{
            // A reset can race ahead of the actual queue operation. Recheck while
            // Write is outstanding; always fence it with a final reset on return.
            bool resetDone=false;
            long until=Environment.TickCount64+10000;
            while(true){
                lock(sync){
                    if(writerExited)break;
                    if(!attempted || resetDone){Monitor.Wait(sync);continue;}
                }
                resetDone=Reset() && (Marshal.ReadInt32(block,FlagsOffset)&Done)!=0;
                // After the maximum clip duration a permanently wedged device
                // should no longer receive frequent resets.
                lock(sync){if(!writerExited)Monitor.Wait(sync,Environment.TickCount64<until?25:1000);}
            }
            registration.Unregister();
            bool reset=attempted;
            for(int i=0;i<=24;i++){
                if(Release(ref reset) || i==24)return;
                Thread.Sleep(4<<Math.Min(i,8));
            }
        }catch(Exception){} // Do not free memory whose release was never acknowledged.
    }

    [StructLayout(LayoutKind.Sequential,Pack=1)]
    internal struct Format {
        internal ushort Tag,Channels;
        internal uint Rate,ByteRate;
        internal ushort Align,Bits,Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Header {
        internal nint Data;
        internal uint Length,Recorded;
        internal nuint User;
        internal uint Flags,Loops;
        internal nint Next;
        internal nuint Reserved;
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    internal struct Time { internal uint Type,Value,Rest; }

#if !INLINE_AUDIO_MOCK
    static class WinMm {
        const string Library="winmm.dll";
        const DllImportSearchPath SystemOnly=DllImportSearchPath.System32;
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutOpen(out nint handle,uint id,ref Format format,nuint callback,nuint user,uint flags);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutPrepareHeader(nint handle,nint header,uint size);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutWrite(nint handle,nint header,uint size);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutGetPosition(nint handle,ref Time time,uint size);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutReset(nint handle);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutUnprepareHeader(nint handle,nint header,uint size);
        [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(SystemOnly)]
        internal static extern uint waveOutClose(nint handle);
    }
#endif
}
