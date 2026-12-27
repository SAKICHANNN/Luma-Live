using System.Globalization;
using System.IO;
using System.Text;

namespace Luma;

public partial class Shell {
    public sealed record Preset(string Name,Recipe Value,string Notice="",string Stats="",int[] Parts=null) {
        public string Line=>Name+"\t"+Value.Share();
        public string Mode=>Value.mode==2?"按画质":
            (Value.ratio>0?Value.ratio+"%":Exact(Value.target)+" MB")+(Value.mode==1?" 上限":" 目标");
        public string Fine=>(Value.Refine()?"余量精修  ·  ":"")+$"{Mode}  ·  {Value.GeometryLabel()}  ·  {new[]{"快速","均衡","精细"}[Value.speed]}";
    }

    public sealed class RecipeBook {
        public IReadOnlyList<Preset> List{get;}
        public string Text=>string.Join("\n",List.Select(x=>x.Line));
        public const int Max=128;
        public RecipeBook():this(new List<Preset>()){}
        private RecipeBook(List<Preset> entries){List=entries.AsReadOnly();}
        static string Name(string s) {
            string label=s??"";
            for(int i=0;i<label.Length;i++){
                char c=label[i];
                if(char.IsSurrogatePair(label,i)){i++;continue;}
                if(char.IsSurrogate(c)||char.IsControl(c)||c is >= '\u2028' and <= '\u202e'
                    or >= '\u2066' and <= '\u2069' or '\ufeff' or '\ufffe' or '\uffff')
                    throw new ArgumentException("名称中有换行或不可见控制符");
            }
            label=label.Trim();
            if(label.Length is 0 or >32)throw new ArgumentException("名称长度应在 1 到 32 之间");
            return label;
        }
        public static RecipeBook Stored(string data) {
            if(string.IsNullOrEmpty(data))return new();
            var book=new RecipeBook().Merge(data);
            if(book.Text!=data)throw new InvalidDataException("方案清单无法完整读取");
            return book;
        }
        public RecipeBook Merge(string text){
            if(text==null||text.Length>32768)throw new ArgumentException("清单过长，请分次导入");
            var items=List.ToList();
            var codes=items.Select(x=>x.Value).ToHashSet();
            int read=0;
            var lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            for(int n=0;n<lines.Length;n++){
                var line=lines[n];
                if(string.IsNullOrWhiteSpace(line))continue;
                read++;
                var pair=line.Split('\t');
                try{
                    if(pair.Length>2)throw new ArgumentException("每行只能放一套方案");
                    var key=pair[^1].Trim();
                    var v=Recipe.FromShare(key)??throw new ArgumentException("方案码无效");
                    var label=Name(pair.Length==1||pair[0].Length==0?"方案 "+(items.Count+1):pair[0]);
                    if(!codes.Add(v))continue;
                    if(items.Count>=Max)throw new ArgumentException("最多可存 128 套");
                    items.Add(new Preset(label,v));
                }catch(ArgumentException e){throw new ArgumentException($"第 {n+1} 行{e.Message}。清单未改动");}
            }
            if(read==0)throw new ArgumentException("请先粘贴方案码或清单");
            return new(items);
        }
        public RecipeBook Remember(string name,Recipe v){
            if(v==null || Recipe.FromShare(v.Share())!=v)throw new ArgumentException("请先检查当前设置");
            return Merge(Name(name)+"\t"+v.Share());
        }
        public RecipeBook Rename(int i,string name){
            var items=List.ToList();
            items[i]=items[i] with {Name=Name(name)};
            return new(items);
        }
        public RecipeBook Remove(int i){
            var items=List.ToList();items.RemoveAt(i);return new(items);
        }
        public static IReadOnlyList<Preset> Stock(){
            using var input=typeof(RecipeBook).Assembly.GetManifestResourceStream("Luma.measured.tsv");
            using var reader=new StreamReader(input??throw new IOException(),Encoding.UTF8);
            var rows=new List<Preset>();
            while(reader.ReadLine() is string line) {
                var v=line.Split('\t');
                if(v.Length!=14)throw new InvalidDataException("内置清单无效");
                var r=Recipe.FromShare(v[1])??throw new InvalidDataException("内置方案码无效");
                string mb(string t)=>(int.Parse(t,CultureInfo.InvariantCulture)/1e6).ToString("F3",CultureInfo.InvariantCulture);
                var stats=$"平均 {mb(v[2])}  ·  最大 {mb(v[3])} MB  ·  高于目标 {v[4]} / 7\n主图 {v[5]} dB  ·  HDR {v[6]} EV\n主视频 SSIM {v[7]}  ·  副视频 {v[8]}";
                rows.Add(new Preset(Name(v[0]),r,v[9],stats,v[10..].Select(q=>int.Parse(q,CultureInfo.InvariantCulture)).ToArray()));
            }
            if(rows.Count!=15 || rows.Select(p=>p.Value).Distinct().Count()!=15)
                throw new InvalidDataException("内置方案缺失");
            return rows.AsReadOnly();
        }
    }
}
