using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace Luma;
public partial class Shell {
    // Same two public camera-profile fingerprints as hdrfit::supported.
    // This lightweight indication does not replace the encoder's own checks.
    public static bool? FitProfile(string path,int primary){
        const string color="d0ebfc5bbfab1749053a304e200f0d1403f082603ea1ed7f3ec02d4201ca1e8a";
        const string gain="b51de386187a797e72db523e6563604ec4098e2497ad96dc34fe7d13d59f10c3";
        static string Hash(ReadOnlySpan<byte> value)=>Convert.ToHexStringLower(SHA256.HashData(value));
        if(primary<4||primary>80000000)return null;
        try{
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length<primary+666)return false;
            Span<byte> bytes=stackalloc byte[666];
            input.Position=primary;input.ReadExactly(bytes);
            if(bytes[664]!=0xff||bytes[665]!=0xdb||Hash(bytes[..664])!=gain)return false;
            int fragments=0;
            for(int pos=2;pos<=primary-4;){
                if(pos>4*1024*1024)return null;
                input.Position=pos;input.ReadExactly(bytes[..4]);
                if(bytes[0]!=0xff||(bytes[1]&0xf0)!=0xe0)return fragments==1;
                int length=bytes[2]*256+bytes[3];
                if(length<2||pos+2+length>primary)return null;
                if(bytes[1]==0xe2&&length>=14){
                    input.ReadExactly(bytes[..12]);
                    if(bytes[..12].SequenceEqual("ICC_PROFILE\0"u8)){
                        if(length!=564)return false;
                        input.ReadExactly(bytes[12..562]);
                        if(Hash(bytes[..562])!=color)return false;
                        fragments++;
                    }
                }
                pos+=2+length;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(NotSupportedException){}
        return null;
    }

    // Reuse the already inspected metadata, including per-photo exceptions.
    // Keep work bounded for albums with many equal-size pictures.
    public static bool NoReduction(Recipe plan,int bytes,bool smaller){
        if(plan.mode==2||smaller)return false;
        int budget=Math.Clamp(plan.Limit(bytes),500000,64000000);
        return budget>=(long)bytes+128;
    }
    void ShowScope(Recipe draft){
        BatchEstimate.Visibility=Visibility.Collapsed;
        if(!draft.Valid()||draft.locked==15||trialEdit>=0||photos.Count<2)return;
        int small=0,keep=0,review=0,skipped=0,first=0,noNeed=0;
        bool one=PerItem.IsChecked==true;
        var current=Current;
        Dictionary<(int,int,int,int,int,int),int> computed=new();
        for(int i=0;i<photos.Count;i++){
            var file=photos[i];
            if(file.result!=""||file.hash==""||file.width<=0||file.height<=0||file.sizes.Length!=4){skipped++;continue;}
            var plan=file==current?draft:file.individual??(one?recipe:draft);
            var key=(file.width,file.height,plan.rule,plan.first,plan.second,plan.edge);
            if(!computed.TryGetValue(key,out int edge)){
                try{edge=plan.EdgeFor(file.width,file.height);}
                catch(ArgumentException){edge=-1;}
                computed[key]=edge;
            }
            bool reduce=edge>0&&edge<Math.Max(file.width,file.height);
            int present=file.videos==1?7:15;
            bool caution=edge<0 || (plan.locked&present)==present || reduce&&plan.EnhanceHighlights()&&file.profile!=true;
            if(plan.mode!=2){
                int overhead=file.size+128;
                for(int k=0;k<4;k++)if((plan.locked&(1<<k))==0)overhead-=file.sizes[k];
                if(plan.Limit(file.size)<=overhead)caution=true;
            }
            if(!caution && NoReduction(plan,file.size,reduce)){noNeed++;continue;}
            if(caution){review++;if(first==0)first=i+1;}
            else if(reduce)small++;else keep++;
        }
        if(keep+small+review+noNeed==0)return;
        BatchEstimate.Visibility=Visibility.Visible;
        string scope=one?(scopeCount==0?"仅本张，重新入队后生效。":$"仅本张，其他 {scopePending-scopeCount} 张保持原设置。"):
            scopeExceptions>0?$"统一设置适用 {scopeCount} 张，另有 {scopeExceptions} 张沿用单独设置。":"";
        BatchEstimate.Text=$"待处理   ·   缩图 {small}   ·   原尺寸 {keep}   ·   需留意 {review}"+
            (scope==""?"":"\n"+scope)+
            (noNeed==0?"":$"\n{noNeed} 张已小于目标，无需重复压缩。")+
            (first==0?"":$"\n先检查第 {first} 张的尺寸、锁定项或高光设置。")+
            (skipped>0?$"\n已完成或未能读取的 {skipped} 张未计入。":"");
        BatchEstimate.Foreground=review>0?amber:navy;
    }
}
