namespace Luma;

public partial class Shell {
    // UI-only selection. Every attempt uses the existing SCALE recipe (3).
    const int StepDown=6;
    static readonly char[] StepSpace=[' ','\t','\n','\v','\f','\r','\u3000'];

    // Percentages use the same fixed-point units as Recipe.Quantity. Keep
    // empty slash segments invalid, while runs of whitespace are one gap.
    public static int[] ParseRetrySteps(string text){
        if(string.IsNullOrEmpty(text))return [];
        var values=new List<int>(6);
        foreach(string segment in text.Split('/')){
            var tokens=segment.Split(StepSpace,StringSplitOptions.RemoveEmptyEntries);
            if(tokens.Length==0 || values.Count+tokens.Length>6)return [];
            foreach(string token in tokens){
                string numeric=token.EndsWith('%')||token.EndsWith('％')?token[..^1]:token;
                if(numeric.Length is <1 or >7 || numeric.Any(c=>!char.IsAsciiDigit(c)&&c!='.'&&c!=','))return [];
                int value=Recipe.Quantity(numeric,true);
                if(value is <1 or >100000 || values.Count>0 && value>=values[^1])return [];
                values.Add(value);
            }
        }
        return values.Count<2?[]:values.ToArray();
    }
}
