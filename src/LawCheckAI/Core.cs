using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System.Net.Http.Json;
using System.Globalization;

namespace LawCheckAI;
public record Citation(string Name, string Article="", string Paragraph="", string Item="", string Subitem="") {
    public string Label => $"「{Name}」" + (Article==""?"":$" 제{Article}")+(Paragraph==""?"":$"제{Paragraph}항")+(Item==""?"":$"제{Item}호")+(Subitem==""?"":$"{Subitem}목");
}
public record LawHit(string Name,string Id,string Target,string Effective,string Agency,string Alias);
public record Evidence(string Id,string Label,string Text,string Effective,string Url);
public record Command(string Scope,string Mode,string Query);
public static class Commands {
    public static readonly string[] PrimaryCommands = ["쳇근거_","쳇공문_"];
    // Legacy aliases remain readable but are no longer advertised.
    public static readonly string[] Names = ["법령지침검토","지침검토","문단검증","전체검증","법령검증","법적근거","법령검색","조문조회","공문수정","법령개정","상담정리","문서요약","계산검증","맞춤법","질문"];
    public static Command Parse(string input) {
        input=input.Trim();
        string scope=input.StartsWith("쳇전문_")?"document":"paragraph";
        string q=scope=="document"?input["쳇전문_".Length..].TrimStart():input;
        if(q.StartsWith("쳇근거_",StringComparison.Ordinal))return new(scope,"근거",q["쳇근거_".Length..].Trim());
        if(q.StartsWith("쳇공문_",StringComparison.Ordinal))return new(scope,"공문",q["쳇공문_".Length..].Trim());
        q=Regex.Replace(q,@"^쳇_","").Trim();
        var mode="auto";
        foreach(var n in Names) if(q.StartsWith(n,StringComparison.Ordinal)) {
            mode=n; q=q[n.Length..].Trim(); if(n=="전체검증")scope="document"; break;
        }
        return new(scope,mode,q);
    }
    public static Citation? Cite(string s) {
        s=s.Trim().Replace("「","").Replace("」","");
        var m=Regex.Match(s,@"^(?<n>.+?)\s*(?:제\s*)?(?<a>\d+)\s*조(?:\s*의\s*(?<b>\d+))?(?:\s*제?\s*(?<p>\d+)\s*항)?(?:\s*제?\s*(?<h>\d+)\s*호)?(?:\s*(?<m>[가-하])\s*목)?\s*$");
        if(m.Success) return new(m.Groups["n"].Value.Trim(),m.Groups["a"].Value+"조"+(m.Groups["b"].Success?"의"+m.Groups["b"].Value:""),m.Groups["p"].Value,m.Groups["h"].Value,m.Groups["m"].Value);
        if(Regex.IsMatch(s,@"(?:법|법률|시행령|시행규칙|조례|규칙|고시)$") && s.Length<100 && !s.Contains('.'))return new(s);
        return null;
    }
    // Unquoted names are matched only against a controlled public legal-title list.
    // Never infer an arbitrary preceding phrase as a law name or send that text to the API.
    static readonly string[] PublicLawNames=[
        "국민기초생활 보장법","기초생활보장법","사회보장급여의 이용ㆍ제공 및 수급권자 발굴에 관한 법률",
        "사회보장급여법","기초연금법","장애인연금법","의료급여법","주거급여법","한부모가족지원법","긴급복지지원법",
        "장애인복지법","사회복지사업법","건축법","국토의 계획 및 이용에 관한 법률","국토계획법","행정절차법","개인정보 보호법",
        "행정기본법","행정대집행법","지방자치법","공유재산 및 물품 관리법","도로법","농지법","산지관리법","폐기물관리법"
    ];
    const string ArticlePattern=@"제?\s*\d+\s*조(?:\s*의\s*\d+)?(?:\s*제?\s*\d+\s*항)?(?:\s*제?\s*\d+\s*호)?(?:\s*[가-하]\s*목)?";
    static readonly Regex QuotedLaw=new(@"「(?<n>[^」\r\n]{2,100})」\s*(?<a>"+ArticlePattern+@")?");
    static readonly Regex PlainLaw=new(@"(?<![가-힣])(?<n>"+string.Join("|",PublicLawNames
        .SelectMany(n=>new[]{n,n+" 시행령",n+" 시행규칙"}).Distinct().OrderByDescending(n=>Normalize(n).Length)
        .Select(n=>string.Join(@"[ \t]*",Normalize(n).Select(ch=>ch=='ㆍ'?"[ㆍ·・]":Regex.Escape(ch.ToString())))))+@")\s*(?<a>"+ArticlePattern+@")");
    static List<(Citation Ref,int Start,int End)> CitationSpans(string text){
        var spans=new List<(Citation Ref,int Start,int End)>();
        void Collect(Regex regex){
            foreach(Match m in regex.Matches(text)){
                if(spans.Any(s=>m.Index<s.End&&m.Index+m.Length>s.Start))continue;
                var a=Cite(m.Groups["n"].Value.Trim()+" "+m.Groups["a"].Value.Trim());
                if(a!=null)spans.Add((a,m.Index,m.Index+m.Length));
            }
        }
        Collect(QuotedLaw);Collect(PlainLaw);
        // Resolve a relative citation only to the closest unambiguous preceding law
        // in the same sentence. Never invent a law name.
        var relative=new Regex(@"(?<![가-힣])(?:같은\s*법|동\s*법)\s*(?<kind>시행령|시행규칙)?\s*(?<a>"+ArticlePattern+@")");
        foreach(Match m in relative.Matches(text)){
            if(spans.Any(s=>m.Index<s.End&&m.Index+m.Length>s.Start))continue;
            var previous=spans.Where(s=>s.End<=m.Index).OrderByDescending(s=>s.End).FirstOrDefault();
            if(previous.Ref==null||!Regex.IsMatch(previous.Ref.Name,@"(?:법|법률)$"))continue;
            var gap=text[previous.End..m.Index];
            if(gap.Length>100||Regex.IsMatch(gap,@"[.!?;\r\n]"))continue;
            var name=previous.Ref.Name+(m.Groups["kind"].Success?" "+m.Groups["kind"].Value:"");
            var citation=Cite(name+" "+m.Groups["a"].Value);
            if(citation!=null)spans.Add((citation,m.Index,m.Index+m.Length));
        }
        return spans.OrderBy(s=>s.Start).ToList();
    }
    public static string WithoutCitations(string text){
        foreach(var span in CitationSpans(text).OrderByDescending(s=>s.Start))text=text[..span.Start]+" "+text[span.End..];
        return text;
    }
    public static List<Citation> ExtractCitations(string text)=>CitationSpans(text).Select(s=>s.Ref)
        .GroupBy(c=>Normalize(c.Label)).Select(g=>g.First()).ToList();
    public static bool HasUnresolvedCitation(string text){
        var spans=CitationSpans(text);
        return Regex.Matches(text,@"(?<!\d)제?\s*\d+\s*조(?=\s|제|의|\d|에|에따라|에의거|부터|까지|[,.;)]|$)")
            .Any(m=>!spans.Any(s=>m.Index>=s.Start&&m.Index+m.Length<=s.End));
    }
    public static string Normalize(string s)=>Regex.Replace(s,@"[\s「」]","").Replace('·','ㆍ').Replace('・','ㆍ').Replace('•','ㆍ');
    public static string ArticleCode(string article) {
        var m=Regex.Match(article,@"^(\d+)조(?:의(\d+))?$");
        if(!m.Success)throw new ArgumentException("조문 번호 오류");
        return int.Parse(m.Groups[1].Value).ToString("D4")+(m.Groups[2].Success?int.Parse(m.Groups[2].Value):0).ToString("D2");
    }
    public static bool Sensitive(string s)=>Regex.IsMatch(s,@"(?<!\d)\d{6}[- ]?[1-8]\d{6}(?!\d)|(?<!\d)01[016789][- ]?\d{3,4}[- ]?\d{4}(?!\d)|[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}");
}
public class Settings {
    public string AiMode {get;set;}="local";
    public string LocalModel {get;set;}="qwen2.5:7b";
    public string Model {get;set;}="gpt-4o-mini";
    public static string SafeMode(string? mode)=>mode is "local" or "manual" or "openai" or "law" ? mode : "local";
    public string Format {get;set;}="auto";
    public bool AutoStart {get;set;}=true;
    public bool StartupPreferenceInitialized {get;set;}=false;
    public string DefaultCommand {get;set;}="쳇근거_";
    public string DefaultReviewScope {get;set;}="paragraph";
    public static string SafeDefaultCommand(string? mode)=>mode=="쳇공문_"?"쳇공문_":"쳇근거_";
    public static string SafeReviewScope(string? scope)=>scope=="document"?"document":"paragraph";
    public bool Tray {get;set;}=true;
    public bool ExternalSuggestions {get;set;}=false;
    public bool ExternalCopyFallback {get;set;}=true;
    public string[] Hotkeys {get;set;}=HotkeySpec.Defaults();
    public bool ExternalAutoReview {get;set;}=false;
    public string ExternalOutput {get;set;}="show";
    public string ExternalBoxFormat {get;set;}="rtf-mono";
    public bool ExternalStyleAuto {get;set;}=true;
    public string ExternalWidthMode {get;set;}="auto";
    public int ExternalWidthMm {get;set;}=170;
    public bool ExternalKeepTogether {get;set;}=true;
    public bool ExternalSelectionInsert {get;set;}=false;
    public string AllowedApps {get;set;}="notepad,WINWORD,EXCEL,Hwp,msedge,chrome";
    public string Jurisdiction {get;set;}="전주시";
    public string GuidelineFolder {get;set;}="";
    public string WritingReferenceFolder {get;set;}="";
    public bool ProofreadAi {get;set;}=true;
    public string UserProofreadRules {get;set;}="";
    public static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LawCheckAI");
    public static Settings Load() {try{var x=JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(Root,"settings.json")))??new();if(!x.StartupPreferenceInitialized)x.AutoStart=true;x.DefaultCommand=SafeDefaultCommand(x.DefaultCommand);x.DefaultReviewScope=SafeReviewScope(x.DefaultReviewScope);x.AiMode=SafeMode(x.AiMode);x.Hotkeys=HotkeySpec.Normalize(x.Hotkeys);x.ExternalOutput=ExternalReview.SafeOutput(x.ExternalOutput);x.ExternalBoxFormat=ReviewBox.SafeFormat(x.ExternalBoxFormat);x.ExternalWidthMode=EditorStyle.SafeWidthMode(x.ExternalWidthMode);x.ExternalWidthMm=EditorStyle.SafeWidthMm(x.ExternalWidthMm);return x;}catch{return new();}}
    public void Save(){Directory.CreateDirectory(Root);var path=Path.Combine(Root,"settings.json");var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(tmp,JsonSerializer.Serialize(this));File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
}
public sealed class LawApi(string oc) {
    static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(35)};
    string? terminalError;
    // Never echo raw XML error text or a credential-bearing request URL.
    public static string ResponseError(XDocument doc){
        if(doc.Root?.Name.LocalName!="Response")return "";
        string text=doc.Root.Value;
        if(text.Contains("사용자")&&(text.Contains("검증")||text.Contains("등록"))||text.Contains("IP주소")||text.Contains("아이피"))
            return "법제처 사용자 인증 실패: OC 승인 및 등록 공인 IP·도메인을 확인하세요 (IP 접속이력).";
        return "법제처 API 오류 응답: 서비스 권한 및 요청 조건을 확인하세요.";
    }
    public async Task<string> Diagnose(CancellationToken ct){
        var hit=await Resolve(new Citation(ReviewHints.Basic),"",ct);
        var doc=await GetDocument(hit,ct,true);
        var items=ParseArticles(doc,hit,new Citation(hit.Name,"8조","3"));
        return "OC 설정 · 목록 조회 · 현행 법령 일련번호 · 본문 및 제8조제3항 확인 성공 ("+items[0].Effective+")";
    }
    // Public official XML only, short-lived memory cache; no queries, documents or credentials stored.
    static readonly object CacheGate=new();
    static readonly Dictionary<string,(DateTimeOffset At,XDocument Doc)> DocCache=new();
    public static void ClearDocumentCache(){lock(CacheGate)DocCache.Clear();}

    static string V(XElement x,params string[] keys)=>x.Elements().FirstOrDefault(y=>keys.Contains(y.Name.LocalName))?.Value.Trim()??"";
    static IEnumerable<XElement> D(XContainer x,string key)=>x.Descendants().Where(e=>e.Name.LocalName==key);
    static async Task<HttpResponseMessage> Download(string url,CancellationToken ct){
        try{return await Http.GetAsync(url,ct);}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new InvalidOperationException("법제처 API 응답 시간 초과. 네트워크와 승인 상태를 확인하세요.");}
        catch(HttpRequestException){throw new InvalidOperationException("법제처 API 연결 실패. 네트워크와 승인 상태를 확인하세요.");}
    }
    async Task<XDocument> Request(string endpoint,Dictionary<string,string> p,CancellationToken ct) {
        if(string.IsNullOrWhiteSpace(oc))throw new InvalidOperationException("법제처 OC 인증값을 설정하세요.");
        if(Volatile.Read(ref terminalError) is string blocked)throw new InvalidOperationException(blocked);
        p["OC"]=oc.Trim();p["type"]="XML";
        var url="https://www.law.go.kr/DRF/"+endpoint+".do?"+string.Join("&",p.Select(x=>Uri.EscapeDataString(x.Key)+"="+Uri.EscapeDataString(x.Value)));
        using var res=await Download(url,ct);
        if(!res.IsSuccessStatusCode){
            string failure="법령 API 응답 오류: "+(int)res.StatusCode;
            if((int)res.StatusCode is 401 or 403){failure+=" · OC/IP 및 API 이용 권한을 확인하세요.";Volatile.Write(ref terminalError,failure);}
            throw new InvalidOperationException(failure);
        }
        var raw=await res.Content.ReadAsStringAsync(ct);
        XDocument document;
        try { using var reader=System.Xml.XmlReader.Create(new StringReader(raw),new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20_000_000});document=XDocument.Load(reader);}
        catch(System.Xml.XmlException){throw new InvalidOperationException("법령 API의 XML 응답을 읽지 못했습니다. 인증 및 이용 승인 상태를 확인하세요.");}
        var error=ResponseError(document);
        if(error!=""){if(error.Contains("사용자 인증 실패"))Volatile.Write(ref terminalError,error);throw new InvalidOperationException(error);}
        return document;
    }
    public async Task<List<LawHit>> Search(string q,string target,CancellationToken ct,bool body=false) {
        var args=new Dictionary<string,string>{{"target",target},{"query",q},{"display",body?"30":"15"},{"search",body?"2":"1"}};
        if(target=="eflaw")args["nw"]="3";else if(target=="ordin")args["nw"]="1";
        var doc=await Request("lawSearch",args,ct);
        return ParseSearch(doc,target);
    }
    public static List<LawHit> ParseSearch(XDocument doc,string target) {
        var error=ResponseError(doc);if(error!="")throw new InvalidOperationException(error);
        return doc.Descendants().Where(x=>V(x,"현행연혁코드") is not ("연혁" or "시행예정")).Select(x=>new LawHit(V(x,"법령명한글","자치법규명"),V(x,"법령일련번호","자치법규일련번호"),target,V(x,"시행일자"),V(x,"소관부처명","지자체기관명"),V(x,"법령약칭명"))).Where(x=>x.Name!=""&&x.Id!="").Distinct().ToList();
    }
    public async Task<LawHit> Resolve(Citation c,string jurisdiction,CancellationToken ct) {
        var target=Regex.IsMatch(c.Name,@"(조례|규칙)$")&&!c.Name.EndsWith("시행규칙")?"ordin":"eflaw";
        var name=c.Name.Replace('·','ㆍ').Replace('・','ㆍ');
        var list=await Search(name,target,ct);
        if(list.Count==0&&target=="ordin"){target="eflaw";list=await Search(name,target,ct);}
        var exact=list.Where(x=>Commands.Normalize(x.Name)==Commands.Normalize(c.Name)||Commands.Normalize(x.Alias)==Commands.Normalize(c.Name)).Where(x=>LawDiscovery.Current(x)).ToList();
        if(target=="ordin")exact=exact.Where(x=>LawDiscovery.InJurisdiction(x,jurisdiction)).ToList();
        if(list.Count==0)throw new InvalidOperationException("법령 검색 결과가 없습니다 (인증 오류 응답과 구분됨). 법령명과 시행일을 확인하세요.");
        if(exact.Count!=1)throw new InvalidOperationException("정확한 현행 법령을 하나로 확정하지 못했습니다: "+c.Name+" (후보: "+string.Join(" / ",list.Take(5).Select(x=>x.Name+" "+x.Agency))+")");
        return exact[0];
    }
    public async Task<XDocument> GetDocument(LawHit hit,CancellationToken ct)=>GetDocument(hit,ct,false);
    async Task<XDocument> GetDocument(LawHit hit,CancellationToken ct,bool fresh) {
        if(string.IsNullOrWhiteSpace(oc))throw new InvalidOperationException("법제처 OC 인증값을 설정하세요.");
        ct.ThrowIfCancellationRequested();
        string cacheKey=hit.Target+":"+hit.Id+":"+hit.Effective;
        if(!fresh)lock(CacheGate){if(DocCache.TryGetValue(cacheKey,out var entry)&&DateTimeOffset.UtcNow-entry.At<TimeSpan.FromMinutes(10)&&entry.At.ToLocalTime().Date==DateTimeOffset.Now.Date)return new XDocument(entry.Doc);}
        var args=new Dictionary<string,string>{{"target",hit.Target},{"MST",hit.Id}};if(hit.Target=="eflaw")args["efYd"]=hit.Effective;
        var document=await Request("lawService",args,ct);
        // Cache only an actual law document, never an API error response.
        if(document.Descendants().Any(x=>(x.Name.LocalName is "조문단위" or "조") && V(x,"조문번호")!="")){
            lock(CacheGate){
                DocCache[cacheKey]=(DateTimeOffset.UtcNow,new XDocument(document));
                while(DocCache.Count>20)DocCache.Remove(DocCache.OrderBy(x=>x.Value.At).First().Key);
            }
        }
        return document;
    }
    public async Task<List<Evidence>> Get(LawHit hit,Citation c,CancellationToken ct) {
        return ParseArticles(await GetDocument(hit,ct),hit,c);
    }
    static string Dig(string s)=>Regex.Match(s,@"\d+").Value.TrimStart('0');
    static string Branch(string s)=>string.IsNullOrWhiteSpace(s)?"":Dig(s);
    static string Content(XElement x)=>string.Join("\n",x.DescendantsAndSelf().Where(y=>new[]{"조문내용","조내용","항내용","호내용","목내용"}.Contains(y.Name.LocalName)).Select(y=>y.Value.Trim()).Where(s=>s!="").Distinct());
    public static List<Evidence> ParseArticles(XDocument doc,LawHit hit,Citation c) {
        var apiError=ResponseError(doc);if(apiError!="")throw new InvalidOperationException(apiError);
        var articles=doc.Descendants().Where(e=>e.Name.LocalName is "조문단위" or "조").Where(x=>V(x,"조문번호")!=""&&V(x,"조문여부")!="전문").ToList();
        var result=new List<Evidence>();
        foreach(var x in articles){
            var raw=V(x,"조문번호"); var num=Dig(raw);var branch=Branch(V(x,"조문가지번호"));
            var match=Regex.Match(V(x,"조문내용","조내용"),@"^\s*제\s*(\d+)\s*조(?:\s*의\s*(\d+))?");
            if(match.Success){num=match.Groups[1].Value;if(match.Groups[2].Success)branch=match.Groups[2].Value;}
            if(num=="")continue;
            var article=num+"조"+(branch==""?"":"의"+branch);
            if(c.Article!=""&&c.Article!=article)continue;
            var selected=x;string p=c.Paragraph,h=c.Item,m=c.Subitem;
            if(p!=""){selected=D(selected,"항").FirstOrDefault(y=>Dig(V(y,"항번호"))==p||(int.TryParse(p,out int pn)&&pn>=1&&pn<=20&&V(y,"항번호")==((char)('①'+pn-1)).ToString()))!;if(selected==null)continue;}
            if(h!=""){selected=D(selected,"호").FirstOrDefault(y=>Dig(V(y,"호번호"))==h)!;if(selected==null)continue;}
            if(m!=""){selected=D(selected,"목").FirstOrDefault(y=>V(y,"목번호").TrimEnd('.')==m)!;if(selected==null)continue;}
            var value=Content(selected);if(value=="")continue;
            var label=new Citation(hit.Name,article,p,h,m).Label;
            var eff=V(x,"조문시행일자");if(eff=="")eff=hit.Effective;
            if(!LawDiscovery.Current(hit with{Effective=eff}))continue;
            var basepath=hit.Target=="ordin"?"자치법규":"법령";
            var url="https://www.law.go.kr/"+basepath+"/"+Uri.EscapeDataString(hit.Name)+"/"+Uri.EscapeDataString("제"+article);
            result.Add(new("",label,value,eff,url));
        }
        if(result.Count==0)throw new InvalidOperationException("요청 조항의 원문을 확인하지 못했습니다. 번호·시행일·API 응답 구조를 확인하세요.");
        return result;
    }
}
