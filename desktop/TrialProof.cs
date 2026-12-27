using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Luma;

public partial class Shell {
    // Lives only in the queue. Encoding an approved photo is a separate
    // engine operation, so replacing the engine with a legacy copy fails closed.
    sealed record TrialProof(string Source,Recipe Settings,int Bytes,string Digest) {
        public static TrialProof Bound(Photo photo,Recipe plan,int bytes,JsonElement reply) {
            var result=new TrialProof(photo.hash,plan,bytes,reply.GetProperty("output_sha256").GetString());
            result.CheckReply(reply);
            if(reply.GetProperty("original").GetInt32()!=photo.size ||
               reply.GetProperty("mode").GetInt32()!=plan.mode ||
               reply.GetProperty("locked").GetInt32()!=plan.locked ||
               reply.GetProperty("ratio").GetInt32()!=plan.ratio ||
               reply.GetProperty("target").GetInt32()!=plan.Limit(photo.size) ||
               reply.GetProperty("file").GetString()!="" || bytes>=photo.size)
                throw new InvalidDataException("试算回执与原片或设置不符");
            return result;
        }
        static bool Hex(string s)=>s is {Length:64} && s.All(Uri.IsHexDigit);
        public bool Matches(Photo photo,Recipe plan)=>
            Hex(Source) && Hex(Digest) && Source.Equals(photo.hash,StringComparison.OrdinalIgnoreCase) &&
            Settings==plan && photo.tested==plan && Bytes==photo.measured && Bytes>0 && Bytes<photo.size;
        public void CheckReply(JsonElement reply) {
            if(Bytes<=0 || !Hex(Source) || !Hex(Digest) || Bytes!=reply.GetProperty("output").GetInt32() ||
               !Source.Equals(reply.GetProperty("source_sha256").GetString(),StringComparison.OrdinalIgnoreCase) ||
               !Digest.Equals(reply.GetProperty("output_sha256").GetString(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("成品与试算不一致，请核对后重新试算");
        }
    }
    string[] CommitArguments(Photo p,string dir,Recipe chosen) {
        var initial=p.individual??recipe;
        if(!p.Pending || ExportPlan(p)!=chosen)throw new InvalidDataException("原片或设置已变化，请重新核对");
        if(!Passed(p,initial)) {
            if(exportTarget is ExportTarget.Within or ExportTarget.Tested)
                throw new InvalidDataException("试算已失效，请重新试算");
            return ["encode",p.path,dir,chosen.EngineJson(p.width,p.height),p.hash];
        }
        if(p.proof is not {} proof || !proof.Matches(p,initial) ||
           (exportTarget==ExportTarget.Within && !Within(p,initial)))
            throw new InvalidDataException("无法核对原试算，请重新试算");
        return ["publish-trial",p.path,dir,chosen.EngineJson(p.width,p.height),p.hash,
                proof.Bytes.ToString(CultureInfo.InvariantCulture),proof.Digest];
    }
}
