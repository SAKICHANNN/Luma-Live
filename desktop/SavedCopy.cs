using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Luma;

public partial class Shell {
    // Captured on the very handle used to check the engine receipt. A new file
    // with the same name and even identical bytes is not the original output.
    sealed record FileKey(uint Volume,uint High,uint Low,uint CreatedHigh,uint CreatedLow){
        [StructLayout(LayoutKind.Sequential)]
        struct HandleInfo {
            public uint Attributes,CreationLow,CreationHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,
                Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll")]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out HandleInfo info);

        public static FileKey Read(FileStream file){
            if(!GetFileInformationByHandle(file.SafeFileHandle,out var info) ||
               (info.IndexHigh|info.IndexLow)==0)return null;
            return new(info.Volume,info.IndexHigh,info.IndexLow,info.CreationHigh,info.CreationLow);
        }
    }
    sealed record SavedCopy(string FileName,int Bytes,string Digest,FileKey Key){
        public string Folder=>Path.GetDirectoryName(FileName);
        public FileStream OpenVerified(){
            if(Key==null || File.GetAttributes(FileName).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(Folder).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
            var file=File.OpenRead(FileName);
            try{
                if(file.Length!=Bytes || Key!=FileKey.Read(file) ||
                   !Convert.ToHexString(SHA256.HashData(file)).Equals(Digest,StringComparison.OrdinalIgnoreCase))
                    throw new IOException();
                file.Position=0;
                return file;
            }catch{file.Dispose();throw;}
        }
        public bool Matches(){
            try{using var file=OpenVerified();return true;}
            catch(Exception){return false;}
        }
    }
    // The completion page owns its original receipt. A later, explicit
    // professional export updates only the lookup for a new selection.
    readonly Dictionary<string,SavedCopy> savedThisSession=new(StringComparer.OrdinalIgnoreCase);
    void RememberCopy(Photo p,SavedCopy receipt){
        savedThisSession[p.hash]=p.copy=receipt;
        p.copyUnavailable=false;
    }
    bool AlreadySaved(Photo p)=>savedThisSession.ContainsKey(p.hash);
    SavedCopy ReceiptFor(Photo p)=>p.result!=""?p.copy:savedThisSession.GetValueOrDefault(p.hash);
    void RecordAvailability(Photo p,bool ok){
        p.copyUnavailable=!ok;
        if(ok || ReceiptFor(p) is not {} copy || copy!=savedThisSession.GetValueOrDefault(p.hash))return;
        // The simple ledger still blocks duplicates. Professional requeue
        // requires explicit review, even if its queue is later cleared.
        if(unconfirmed.TryAdd(p.hash,new(copy.Folder,Path.GetFileName(copy.FileName),
            "之前的副本无法核对，请先检查原保存位置。\n"+copy.FileName,true))){
            foreach(var queued in photos.Where(item=>item.hash==p.hash))CheckReceipt(queued);
        }
    }
    bool verifyingCopies;
    static void OpenFolder(string folder){
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException();
        Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
    }
    async Task RevealCopies(Photo[] items,Action<string> open){
        if(!CanChange || items.Length==0)return;
        var copies=items.Select(ReceiptFor).ToArray();
        if(copies.Any(c=>c==null)){
            Explain("无法核对副本","缺少保存记录，未重新保存。",EasyPrimary);
            return;
        }
        var groups=items.GroupBy(p=>ReceiptFor(p).Folder,StringComparer.OrdinalIgnoreCase).ToArray();
        if(groups.Length>1){
            PrepareSheet("选择保存位置",EasyPrimary);
            foreach(var group in groups){
                AddNote(group.Key);
                var rows=group.ToArray();
                AddChoice($"查看 {rows.Length} 张副本",()=>_ = RevealCopies(rows,open));
            }
            FocusSheet();return;
        }
        // Folder reveal never opens an unverified output. Recheck on every
        // activation, including from a previously validated details sheet.
        verifyingCopies=true;EasySurface.IsEnabled=false;
        var previous=EasyPrimary.Content;
        EasyPrimary.Content="正在核对副本";
        bool[] valid;
        try{
            valid=await Task.Run(()=>copies.Select(c=>c.Matches()).ToArray());
        }finally{
            verifyingCopies=false;EasySurface.IsEnabled=true;
            EasyPrimary.Content=previous;EasyPrimary.Focus();
        }
        for(int i=0;i<items.Length;i++)RecordAvailability(items[i],valid[i]);
        if(step==SimpleStep.Ready)ReviewSelection();
        else if(step==SimpleStep.Finished && items.Any(p=>p.result!=""))ShowCompletion();
        if(valid.Any(ok=>!ok)){
            var missing=copies.Where((_,i)=>!valid[i]).Select(c=>c.FileName);
            Explain("无法核对副本","以下副本可能已移动、删除、修改或暂时无法读取。未重复保存。\n\n原保存位置\n"+
                string.Join("\n",missing),EasyPrimary);
            return;
        }
        try{open(groups[0].Key);}
        catch(Exception){Explain("无法打开文件夹","请检查保存位置\n"+groups[0].Key,EasyPrimary);}
    }
}
