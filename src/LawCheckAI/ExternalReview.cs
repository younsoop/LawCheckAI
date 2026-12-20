using System;
using System.Linq;
namespace LawCheckAI;
public static class ExternalReview {
    public static string SafeOutput(string? value)=>value=="insert"?"insert":"show";
    public static bool CanBackground(Settings settings)=>settings.ExternalAutoReview&&(settings.AiMode is "local" or "law");
    public static bool IsSingleParagraph(string raw)=>!string.IsNullOrWhiteSpace(raw)&&raw.Length<=30000&&!raw.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    // Some clipboard providers append a single CRLF to selected text even when
    // the paragraph mark wasn't selected. Accept only the same one-paragraph body.
    // The caller must separately verify the caret's ending characters before paste.
    public static string? SelectionBody(string raw){
        if(raw.EndsWith("\r\n",StringComparison.Ordinal))raw=raw[..^2];
        else if(raw.EndsWith("\n",StringComparison.Ordinal)||raw.EndsWith("\r",StringComparison.Ordinal))raw=raw[..^1];
        return IsSingleParagraph(raw)?raw:null;
    }
    // HWP clipboard can contain the selected paragraph plus trailing blank
    // paragraph marks. Permit at most two trailing line endings ONLY in this
    // HWP capture path; internal paragraph separators and tabs remain forbidden.
    public static (string? Body,int TrailingBreaks) HwpSelection(string raw){
        int count=0,end=raw.Length;
        while(end>0&&(raw[end-1] is '\r' or '\n')){
            if(raw[end-1]=='\n'&&end>=2&&raw[end-2]=='\r')end-=2;
            else end--;
            count++;
        }
        string body=raw[..end];
        return (count<=2&&IsSingleParagraph(body)?body:null,count);
    }
    public static bool SameHwpSelection(string original,string repeated){
        var first=HwpSelection(original);var second=HwpSelection(repeated);
        // Re-copy of the user's original block must preserve the extra mark
        // count; a lone provider-appended line ending can vary.
        return first.Body!=null&&first.Body==second.Body&&
            (first.TrailingBreaks==second.TrailingBreaks||first.TrailingBreaks<=1&&second.TrailingBreaks<=1);
    }
    public static bool HwpFullParagraphMatches(string original,string rebuilt)=>
        HwpSelection(original).Body is string body&&SelectionBody(rebuilt)==body;
    // A real, fresh clipboard read of only paragraph terminators is a blank
    // candidate. Null/unavailable data and other whitespace are not proof.
    public static bool IsHwpBlankClipboard(string? text)=>text!=null&&text.All(c=>c is '\r' or '\n');
    public static bool CanStepBackHwp(string original,bool confirmedBlank,int alreadyMoved){
        var selection=HwpSelection(original);
        return confirmedBlank&&selection.Body!=null&&alreadyMoved>=0&&alreadyMoved<selection.TrailingBreaks;
    }
    // Select at most eight Unicode text elements; never split a surrogate
    // pair or combining sequence when constructing the expected suffix.
    public static (int Count,string Expected) EndProbe(string body){
        var starts=System.Globalization.StringInfo.ParseCombiningCharacters(body);
        if(starts.Length==0)throw new ArgumentException("Empty paragraph.",nameof(body));
        int count=Math.Min(8,starts.Length);
        return (count,body[starts[^count]..]);
    }
    public static bool SameSingleParagraph(string a,string b)=>SelectionBody(a) is string text&&SelectionBody(b)==text;
    public static bool CanInsert(Settings settings,string command,Finding result)=>settings.ExternalAutoReview&&settings.ExternalOutput=="insert"&&settings.AiMode=="local"&&Commands.Parse(command).Scope=="paragraph"&&(Commands.Parse(command).Mode is not ("지침검토" or "법령지침검토"))&&
        (result.Status is "적합" or "보완 권고" or "판단 유보" or "AI 보조 결과") &&
        !string.IsNullOrWhiteSpace(result.Rewrite)&&result.Rewrite.Length<=30000&&!Commands.Sensitive(result.Rewrite)&&
        !result.Rewrite.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t'))&&
        !result.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처")||w.Contains("AI 검토:"));
    public static string Draft(Finding result)=>"【검토용 수정 문안 · "+result.Status+"】\r\n"+result.Rewrite.Trim().Replace("\r\n","\n").Replace("\r","\n").Replace("\n","\r\n");
}
