using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace LawCheckAI;

public record GuidelinePart(string Location,string Text);
public record GuidelineEvidence(string Id,string File,string Location,string Text,long Length,long ModifiedTicks,string ReviewState="검색 후보");
public record GuidelineLocationGroup(string Location,string[] Ids){
    public string DisplayLocation=>GuidelineDisplay.LocationLabel(Location);
}
public record GuidelineFileGroup(string File,GuidelineLocationGroup[] Locations){
    public string DisplayFile=>GuidelineDisplay.FileLabel(File);
    public string ReferenceLine=>string.Join(" · ",Locations.Select(x=>x.DisplayLocation+" ["+string.Join(", ",x.Ids)+"]"));
}
public static class GuidelineDisplay {
    public static string FileLabel(string file)=>Regex.Replace(file,@"\.(pdf|hwpx|docx|txt|md)$","",RegexOptions.IgnoreCase);
    public static string LocationLabel(string location)=>Regex.Replace(location,@"^PDF (?=\d+쪽)","",RegexOptions.IgnoreCase);
    public static string WarningLabel(string warning)=>Regex.Replace(warning,@"\.pdf(?=:\s)", "",RegexOptions.IgnoreCase);

    static readonly Regex CharacterRange=new(@" · 문자 (\d+)~\d+$");
    static string BaseLocation(string location)=>CharacterRange.Replace(location,"");
    // Numeric natural ordering also handles section/paragraph and line ranges.
    static string SortLocation(string location)=>Regex.Replace(location,@"\d+",m=>m.Value.PadLeft(12,'0'));
    static int CharStart(string location){
        var match=CharacterRange.Match(location);
        return match.Success&&int.TryParse(match.Groups[1].Value,out int start)?start:0;
    }
    public static GuidelineFileGroup[] Group(IEnumerable<GuidelineEvidence> sources)=>sources
        .GroupBy(x=>(File:x.File.ToUpperInvariant(),x.Length,x.ModifiedTicks))
        .Select(file=>new GuidelineFileGroup(file.First().File,file
            .GroupBy(x=>BaseLocation(x.Location))
            .OrderBy(x=>SortLocation(x.Key),StringComparer.Ordinal)
            .Select(location=>new GuidelineLocationGroup(location.Key,location.OrderBy(x=>CharStart(x.Location)).Select(x=>x.Id).ToArray()))
            .ToArray())).ToArray();
}
public record GuidelineFileStat(string File,int BlankParts,string Warning,int Chunks=0);
public record GuidelineIndexInfo(int Files,int Chunks,int Reused,int Read,int Skipped,bool Limited,string[] Warnings,string IndexedAt="",bool Persistent=false,bool SnapshotReused=false,GuidelineFileStat[]? FileStats=null){
    public int BlankParts=>(FileStats??[]).Sum(s=>s.BlankParts);
}
public record GuidelineSearch(GuidelineIndexInfo Info,GuidelineEvidence[] Sources,int CandidateCount=0,string[]? Domains=null);
public sealed class GuidelineProfile {
    sealed record Domain(string Name,string[] Titles,string[] Triggers);
    static readonly Domain[] Rules=[
        new("국민기초생활보장",["국민기초생활보장","기초생활보장","생계급여"],["국민기초생활","기초생활보장","생계급여","조건부수급","교정시설","보장시설","부양의무자","부양능력","부양비","부양거부","부양기피","부양곤란"]),
        new("의료급여",["의료급여"],["의료급여","의료급여수급권","의료급여일수","의료급여기관"]),
        new("기초연금",["기초연금"],["기초연금","기초연금수급","기초연금수급권"]),
        new("장애인연금",["장애인연금"],["장애인연금","장애인연금수급","장애인급여"]),
        new("장애인복지",["장애인복지"],["장애인등록","장애정도","장애수당","장애아동수당","장애인급여","장애인복지","장애인활동지원","중증장애인"]),
        new("주거급여",["주거급여"],["주거급여","임차급여","수선유지급여","기준임대료"]),
        new("한부모가족",["한부모가족","한부모"],["한부모가족","한부모","아동양육비","한부모양육비","청소년한부모"]),
        new("긴급복지",["긴급복지"],["긴급복지","긴급지원"])
    ];
    static readonly string[][] Aliases=[
        ["부양의무자","부양능력","부양비","부양거부","부양기피","부양곤란","부양의무","부양받을수없는"],
        ["교정시설","교도소","구치소","수용자","수용기간"],
        ["국민기초생활보장","기초생활보장","기초생활수급자"],
        ["소득인정액","소득평가액","재산의소득환산액"],
        ["장애정도","장애등급","장애인등록"],
        ["임차급여","임차료","기준임대료"],
        ["한부모가족","모자가족","부자가족","청소년한부모"]
    ];
    static readonly Regex Space=new(@"\s+");
    public static string Compact(string s)=>Space.Replace(s.Normalize(NormalizationForm.FormKC).ToLowerInvariant(),"");
    readonly Dictionary<string,int> priorities=new(StringComparer.Ordinal);
    public string[] Domains {get;}
    public bool FocusLivelihood {get;}
    public bool FocusMulti {get;}
    public string[][] FocusTopics {get;}
    public string[] ExplicitDomains {get;}
    public bool RestrictFiles {get;}
    public string[] AllowedDomains {get;}
    const string Common="사회보장급여 공통업무";
    public string[] Anchors {get;}
    public string[] Expanded {get;}
    public GuidelineProfile(string query,DocumentIntent? intent=null){
        var q=Compact(Commands.WithoutCitations(query));
        FocusLivelihood=ReviewHints.IsLivelihoodAmountInquiry(query)&&!Rules.Where(r=>r.Name!="국민기초생활보장").Any(r=>r.Titles.Any(t=>q.Contains(t,StringComparison.Ordinal)));
        var direct=Rules.Where(d=>d.Triggers.Any(t=>q.Contains(t,StringComparison.Ordinal))).ToArray();
        var named=direct.Where(d=>d.Name!="국민기초생활보장"||d.Titles.Any(t=>q.Contains(t,StringComparison.Ordinal))).ToArray();
        ExplicitDomains=named.Select(d=>d.Name).ToArray();
        RestrictFiles=ExplicitDomains.Length>0;
        FocusMulti=ReviewHints.IsBenefitChange(query)&&ExplicitDomains.Length>=2;
        FocusTopics=FocusMulti?[]:DocumentIntentAnalyzer.Focus(query,intent);
        bool explicitDomain=RestrictFiles;
        foreach(var d in direct){
            // A named benefit outranks an implicit shared concept (e.g. medical + support obligations).
            int tier=d.Titles.Any(t=>q.Contains(t,StringComparison.Ordinal))?3:explicitDomain&&d.Name=="국민기초생활보장"?1:2;
            priorities[d.Name]=tier;
        }
        if(!RestrictFiles&&!FocusMulti&&Aliases[0].Any(t=>q.Contains(t,StringComparison.Ordinal))){
            priorities.TryAdd("국민기초생활보장",explicitDomain?1:2);
            priorities.TryAdd("의료급여",1);
        }
        if(!RestrictFiles&&!FocusLivelihood&&!FocusMulti&&Aliases[3].Any(t=>q.Contains(t,StringComparison.Ordinal))){
            priorities.TryAdd("국민기초생활보장",explicitDomain?1:2);
            priorities.TryAdd("기초연금",1);priorities.TryAdd("장애인연금",1);priorities.TryAdd("주거급여",1);
        }
        if(!FocusMulti&&q.Contains("중증장애인",StringComparison.Ordinal))priorities.TryAdd("장애인연금",1);
        if(RestrictFiles){
            // Only named programs, their applicable basic-livelihood umbrella and common guide.
            // Shared terms (income, recipient, documents) never authorize another program.
            if(!FocusMulti && ExplicitDomains.Any(d=>d is "주거급여" or "의료급여"))
                priorities.TryAdd("국민기초생활보장",1);
            foreach(var d in priorities.Keys.ToArray())
                if(!ExplicitDomains.Contains(d)&&!(d=="국민기초생활보장"&&!FocusMulti&&ExplicitDomains.Any(x=>x is "주거급여" or "의료급여"))&&
                    !(d=="장애인연금"&&ExplicitDomains.Contains("장애인복지")&&q.Contains("중증장애인",StringComparison.Ordinal)))
                    priorities.Remove(d);
        }
        Domains=priorities.OrderByDescending(p=>p.Value).Select(p=>p.Key).ToArray();
        AllowedDomains=RestrictFiles?(FocusMulti?Domains:Domains.Append(Common).ToArray()):[];
        var matchingAliases=Aliases.Where(a=>a.Any(t=>q.Contains(t,StringComparison.Ordinal))).ToArray();
        Anchors=direct.SelectMany(d=>d.Triggers).Concat(matchingAliases.SelectMany(a=>a)).Where(t=>q.Contains(t,StringComparison.Ordinal)).Distinct().ToArray();
        Expanded=matchingAliases.SelectMany(a=>a).Where(t=>!q.Contains(t,StringComparison.Ordinal)).Distinct().Take(24).ToArray();
        if(FocusMulti)Expanded=Expanded.Concat(new[]{"급여변경","급여의변경","환수","반환","과오지급","과다지급","소급","증액","감액","변동"}).Distinct().ToArray();
    }
    public string FileDomain(string file){
        var title=Compact(Path.GetFileNameWithoutExtension(file));
        if(title.Contains("사회보장급여공통업무",StringComparison.Ordinal)||title.Contains("사회보장급여공통",StringComparison.Ordinal))return Common;
        return Rules.FirstOrDefault(r=>r.Titles.Any(t=>title.Contains(t,StringComparison.Ordinal)))?.Name??"";
    }
    public bool AllowsFile(string file){
        if(!RestrictFiles)return true;
        var domain=FileDomain(file);
        if(!AllowedDomains.Contains(domain))return false;
        // A housing-only question uses the three requested official guide families,
        // not other training/reference material which happens to share the program name.
        if(ExplicitDomains.Length==1&&ExplicitDomains[0]=="주거급여"&&domain!=Common)
            return Compact(Path.GetFileNameWithoutExtension(file)).Contains("사업안내",StringComparison.Ordinal);
        return true;
    }
    public int Priority(string file){
        if(!AllowsFile(file))return 0;
        if(FileDomain(file)==Common)return RestrictFiles?1:0;
        var title=Compact(Path.GetFileNameWithoutExtension(file));
        return Rules.Where(r=>r.Titles.Any(t=>title.Contains(t,StringComparison.Ordinal))).Select(r=>priorities.GetValueOrDefault(r.Name)).DefaultIfEmpty(0).Max();
    }
}

public sealed class GuidelineIndex {
    public static GuidelineIndex Shared {get;}=new(Settings.Root);
    // An optional persistent store is used by the Windows app. In-memory mode is useful for tests.
    readonly string? persistenceRoot;
    public GuidelineIndex(string? persistenceRoot=null){this.persistenceRoot=persistenceRoot;}
    public record SnapshotPiece(string File,string Location,string Text,long Length,long ModifiedTicks);
    public record Snapshot(int Version,string Root,GuidelineIndexInfo Info,SnapshotPiece[] Pieces);
    const int SnapshotVersion=3; // wider coverage and whitespace-aware postings; one complete rebuild.
    const long MaxSnapshotBytes=160L*1024*1024;
    static readonly byte[] SnapshotEntropy=Encoding.UTF8.GetBytes("LawCheckAI.GuidelineIndex.v1");
    static readonly JsonSerializerOptions SnapshotJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    GuidelineIndexInfo? storedInfo;
    const int MaxFiles=800,MaxChunks=48000,MaxFileChars=8_000_000,ChunkSize=800,Overlap=130;
    const long MaxFileBytes=200L*1024*1024;
    static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){".pdf",".txt",".md",".docx",".hwpx"};
    static readonly HashSet<string> Stop=new(StringComparer.OrdinalIgnoreCase){"대하여","위하여","관하여","따라","다음","합니다","있는","있습니다","주시기","바랍니다","검토","검증","관련","내용","문서","요청","확인","하여","하는","에서","으로","에게","등을","대상","여부"};
    sealed record Chunk(string File,string Location,string Text,long Length,long ModifiedTicks,string[] Terms);
    sealed record Cached(long Length,long Ticks,Chunk[] Chunks,string Warning,int BlankParts=0);
    readonly object gate=new();
    Dictionary<string,Cached> cache=new(StringComparer.OrdinalIgnoreCase);
    string currentRoot="";
    Chunk[] chunks=[];
    Dictionary<string,List<int>> postings=new(StringComparer.Ordinal);
    public static bool Supported(string path)=>Extensions.Contains(Path.GetExtension(path));
    public static string ValidateRoot(string folder){
        if(string.IsNullOrWhiteSpace(folder))throw new InvalidOperationException("환경설정에서 업무 지침 폴더를 먼저 지정하세요.");
        string root=Path.GetFullPath(folder);
        if(!Directory.Exists(root))throw new InvalidOperationException("지정한 지침 폴더를 찾을 수 없습니다.");
        if(Path.GetPathRoot(root)?.TrimEnd(Path.DirectorySeparatorChar)==root.TrimEnd(Path.DirectorySeparatorChar))throw new InvalidOperationException("드라이브 전체가 아닌 지침 전용 폴더를 선택하세요.");
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("바로가기·연결 폴더 대신 실제 지침 폴더를 지정하세요.");
        return root;
    }
    public static HashSet<string> Tokens(string text){
        var result=new HashSet<string>(StringComparer.Ordinal);
        foreach(Match m in Regex.Matches(text.ToLowerInvariant().Normalize(NormalizationForm.FormKC),@"[가-힣]{2,}|[a-z0-9]{2,}")){
            var word=m.Value;
            if(Stop.Contains(word))continue;
            if(word.Length<=32)result.Add(word);
            if(word[0]>='가'&&word[0]<='힣')
                for(int i=0;i+1<word.Length;i++){var pair=word.Substring(i,2);if(!Stop.Contains(pair))result.Add(pair);}
        }
        return result;
    }
    static string[] IndexTokens(string text,Dictionary<string,string> pool){
        var terms=Tokens(text);
        // PDF extractors sometimes insert spaces between letters; support those exact phrases via adjacent Korean pairs.
        var compact=GuidelineProfile.Compact(text);
        for(int i=0;i+1<compact.Length;i++)
            if((compact[i] is >= '가' and <= '힣') && (compact[i+1] is >= '가' and <= '힣'))
                terms.Add(compact.Substring(i,2));
        var result=new string[terms.Count];int pos=0;
        foreach(var term in terms){
            if(!pool.TryGetValue(term,out var shared))pool[term]=shared=term;
            result[pos++]=shared;
        }
        return result;
    }
    static IEnumerable<GuidelinePart> Split(GuidelinePart part){
        var raw=part.Text.Replace("\r\n","\n").Replace('\r','\n');
        for(int start=0;start<raw.Length;){
            int end=Math.Min(raw.Length,start+ChunkSize);
            if(end<raw.Length){
                int br=raw.LastIndexOf('\n',end-1,end-start);
                if(br>start+ChunkSize/2)end=br+1;
                if(char.IsHighSurrogate(raw[end-1]))end--;
            }
            var text=raw[start..end].Trim();
            if(text.Length>=10)yield return new(part.Location+(raw.Length>ChunkSize?$" · 문자 {start+1}~{end}":""),text);
            if(end>=raw.Length)break;
            start=Math.Max(start+1,end-Overlap);
            if(start<raw.Length&&char.IsLowSurrogate(raw[start]))start++;
        }
    }
    static XDocument ReadXml(ZipArchiveEntry entry){
        if(entry.Length>20L*1024*1024)throw new InvalidDataException("문서 XML 크기 제한");
        using var stream=entry.Open();
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20_000_000});
        return XDocument.Load(reader);
    }
    static IEnumerable<GuidelinePart> ReadParts(string path,CancellationToken ct){
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext==".pdf"){
            using var pdf=PdfDocument.Open(path);
            foreach(var page in pdf.GetPages()){
                ct.ThrowIfCancellationRequested();
                yield return new($"PDF {page.Number}쪽",ContentOrderTextExtractor.GetText(page));
            }
        }else if(ext is ".docx" or ".hwpx"){
            using var zip=ZipFile.OpenRead(path);
            var entries=ext==".docx"?zip.Entries.Where(e=>e.FullName=="word/document.xml"):
                zip.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^Contents/section\d+\.xml$",RegexOptions.IgnoreCase))
                .OrderBy(e=>int.TryParse(Regex.Match(e.Name,@"\d+").Value,out int n)?n:0);
            int section=0;
            foreach(var e in entries){
                ct.ThrowIfCancellationRequested();section++;
                var doc=ReadXml(e);
                int n=0,from=1;
                var buffer=new StringBuilder();
                foreach(var p in doc.Descendants().Where(x=>x.Name.LocalName=="p")){
                    ct.ThrowIfCancellationRequested();n++;
                    // Nested table paragraphs are indexed separately; don't repeat their text in the parent paragraph.
                    string text=string.Concat(p.Descendants().Where(x=>x.Name.LocalName=="t"&&x.Ancestors().FirstOrDefault(a=>a.Name.LocalName=="p")==p).Select(t=>t.Value));
                    if(buffer.Length>0&&buffer.Length+text.Length>ChunkSize){yield return new(ext==".docx"?$"본문 문단 {from}~{n-1}":$"구역 {section} · 문단 {from}~{n-1}",buffer.ToString());buffer.Clear();from=n;}
                    if(text.Length>0)buffer.AppendLine(text);
                }
                if(buffer.Length>0)yield return new(ext==".docx"?$"본문 문단 {from}~{n}":$"구역 {section} · 문단 {from}~{n}",buffer.ToString());
            }
        }else{
            // Strict UTF-8 or BOM; legacy Korean text falls back to CP949.
            byte[] bytes=File.ReadAllBytes(path);
            string text;
            try{using var r=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);text=r.ReadToEnd();}
            catch(DecoderFallbackException){Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);text=Encoding.GetEncoding(949,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(bytes);}
            var lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');var buffer=new StringBuilder();int from=1;
            for(int i=0;i<lines.Length;i++){
                ct.ThrowIfCancellationRequested();
                if(buffer.Length>0&&buffer.Length+lines[i].Length>ChunkSize){yield return new($"텍스트 {from}~{i}행",buffer.ToString());buffer.Clear();from=i+1;}
                if(lines[i].Length>0)buffer.AppendLine(lines[i]);
            }
            if(buffer.Length>0)yield return new($"텍스트 {from}~{lines.Length}행",buffer.ToString());
        }
    }
    static Cached ReadFile(string path,string relative,FileInfo f,CancellationToken ct,Dictionary<string,string> pool){
        if(f.Length>MaxFileBytes||((Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md")&&f.Length>20L*1024*1024))return new(f.Length,f.LastWriteTimeUtc.Ticks,[],relative+": 파일 크기 한도 초과 (PDF/문서 200MB, 텍스트 20MB)");
        var list=new List<Chunk>();int chars=0;int blankParts=0;bool truncated=false;
        foreach(var part in ReadParts(path,ct)){
            ct.ThrowIfCancellationRequested();
            chars+=part.Text.Length;
            if(chars>MaxFileChars){truncated=true;break;}
            if(string.IsNullOrWhiteSpace(part.Text)){blankParts++;continue;}
            foreach(var piece in Split(part)){
                // This dedicated folder is for public guidelines only. Preserve original text; no identifier-pattern filter.
                // Do not log the text or publish it to external AI.
                var terms=IndexTokens(piece.Text,pool);
                if(terms.Length>0)list.Add(new(relative,piece.Location,piece.Text,f.Length,f.LastWriteTimeUtc.Ticks,terms));
                if(list.Count>=MaxChunks){truncated=true;break;}
            }
            if(truncated)break;
        }
        return new(f.Length,f.LastWriteTimeUtc.Ticks,list.ToArray(),truncated?relative+": 추출 한도 초과(일부만 색인)":list.Count==0?relative+": 검색 가능한 텍스트 없음(스캔·문서 형식 확인)":"",blankParts);
    }
    string SnapshotPath(string root){
        var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())));
        return Path.Combine(persistenceRoot!,"guideline-index",id+".dpapi");
    }
    void Install(string root,Chunk[] items,Dictionary<string,Cached> files,GuidelineIndexInfo info){
        var newPostings=new Dictionary<string,List<int>>(StringComparer.Ordinal);
        for(int i=0;i<items.Length;i++)foreach(var term in items[i].Terms){
            if(!newPostings.TryGetValue(term,out var list))newPostings[term]=list=new();
            list.Add(i);
        }
        cache=files;currentRoot=root;chunks=items;postings=newPostings;storedInfo=info;
    }
    void SaveSnapshot(string root,Chunk[] items,GuidelineIndexInfo info,CancellationToken ct){
        if(persistenceRoot==null)return;
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("지침 암호화 색인은 Windows 전용입니다.");
        var snapshot=new Snapshot(SnapshotVersion,root,info,items.Select(c=>new SnapshotPiece(c.File,c.Location,c.Text,c.Length,c.ModifiedTicks)).ToArray());
        var plain=JsonSerializer.SerializeToUtf8Bytes(snapshot,SnapshotJson);
        byte[] encrypted;
        try{
            if(plain.LongLength>MaxSnapshotBytes)throw new InvalidOperationException("색인 저장 한도를 초과했습니다. 지침 폴더를 나누어 주세요.");
            ct.ThrowIfCancellationRequested();
            encrypted=ProtectedData.Protect(plain,SnapshotEntropy,DataProtectionScope.CurrentUser);
        }finally{CryptographicOperations.ZeroMemory(plain);}
        var path=SnapshotPath(root);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,encrypted);ct.ThrowIfCancellationRequested();File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    bool LoadSnapshot(string root,CancellationToken ct){
        if(storedInfo!=null&&currentRoot.Equals(root,StringComparison.OrdinalIgnoreCase))return true;
        if(persistenceRoot==null||!File.Exists(SnapshotPath(root)))return false;
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("지침 암호화 색인은 Windows 전용입니다.");
        byte[]? plain=null;
        try{
            var path=SnapshotPath(root);
            if(new FileInfo(path).Length>MaxSnapshotBytes+65536)throw new InvalidDataException();
            plain=ProtectedData.Unprotect(File.ReadAllBytes(path),SnapshotEntropy,DataProtectionScope.CurrentUser);
            var snapshot=JsonSerializer.Deserialize<Snapshot>(plain,SnapshotJson)??throw new InvalidDataException();
            if(snapshot.Version is 1 or 2)throw new InvalidOperationException("이전 색인은 지침 내용이 누락되었을 수 있습니다. 환경설정에서 전체 다시 색인을 한 번 실행하세요.");
            if(snapshot.Version!=SnapshotVersion||!root.Equals(snapshot.Root,StringComparison.OrdinalIgnoreCase)||snapshot.Pieces.Length>MaxChunks||snapshot.Info.Chunks!=snapshot.Pieces.Length)throw new InvalidDataException();
            var items=new List<Chunk>();var pool=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var p in snapshot.Pieces){
                ct.ThrowIfCancellationRequested();
                // Validate structure and source path; public guideline text is not screened for identifier patterns.
                if(p.Text.Length>ChunkSize||Path.IsPathRooted(p.File)||!Supported(p.File))throw new InvalidDataException();
                var rel=Path.GetRelativePath(root,Path.GetFullPath(Path.Combine(root,p.File)));
                if(rel==".."||rel.StartsWith(".."+Path.DirectorySeparatorChar)||Path.IsPathRooted(rel))throw new InvalidDataException();
                items.Add(new(p.File,p.Location,p.Text,p.Length,p.ModifiedTicks,IndexTokens(p.Text,pool)));
            }
            // Reconstruct the already-extracted per-file cache and inverted index; do not open original files.
            var stats=(snapshot.Info.FileStats??[]).ToDictionary(x=>x.File,StringComparer.OrdinalIgnoreCase);
            var files=items.GroupBy(c=>c.File,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>Path.Combine(root,g.Key),g=>{stats.TryGetValue(g.Key,out var stat);return new Cached(g.First().Length,g.First().ModifiedTicks,g.ToArray(),stat?.Warning??"",stat?.BlankParts??0);},StringComparer.OrdinalIgnoreCase);
            Install(root,items.ToArray(),files,snapshot.Info);
            return true;
        }catch(OperationCanceledException){throw;}
        catch(InvalidOperationException ex) when(ex.Message.StartsWith("이전 색인은",StringComparison.Ordinal)){throw;}
        catch{throw new InvalidOperationException("저장된 지침 색인을 읽을 수 없습니다. 환경설정에서 전체 다시 색인하세요.");}
        finally{if(plain!=null)CryptographicOperations.ZeroMemory(plain);}
    }
    GuidelineIndexInfo ReusedInfo(){var info=storedInfo??throw new InvalidOperationException("저장 색인 없음");return info with{Read=0,Reused=info.Files,SnapshotReused=true};}
    GuidelineIndexInfo Refresh(string folder,CancellationToken ct,bool force){
        string root=ValidateRoot(folder);
        if(!force)LoadSnapshot(root,ct);
        var old=(!force&&storedInfo?.Limited!=true&&string.Equals(root,currentRoot,StringComparison.OrdinalIgnoreCase))?cache:new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
        var next=new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
        var pool=new Dictionary<string,string>(StringComparer.Ordinal);
        var all=new List<Chunk>();var stats=new List<GuidelineFileStat>();var warnings=new List<string>();int reused=0,read=0,skipped=0,files=0;bool limited=false,globalLimit=false;
        void Warn(string text){if(warnings.Count<25)warnings.Add(text);}
        var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System,MaxRecursionDepth=20};
        foreach(var path in Directory.EnumerateFiles(root,"*",options).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)){
            ct.ThrowIfCancellationRequested();
            if(!Supported(path)){if(Path.GetExtension(path).Equals(".hwp",StringComparison.OrdinalIgnoreCase)){skipped++;Warn(Path.GetRelativePath(root,path)+": HWP는 PDF 또는 HWPX로 변환 필요");}continue;}
            if(files>=MaxFiles||all.Count>=MaxChunks){limited=true;globalLimit=true;break;}
            files++;
            string relative=Path.GetRelativePath(root,path);
            try{
                var f=new FileInfo(path);long length=f.Length,ticks=f.LastWriteTimeUtc.Ticks;
                Cached item;
                if(old.TryGetValue(path,out var cached)&&cached.Length==length&&cached.Ticks==ticks){item=cached;reused++;}
                else{item=ReadFile(path,relative,f,ct,pool);read++;}
                f.Refresh();
                if(!f.Exists||f.Length!=length||f.LastWriteTimeUtc.Ticks!=ticks){skipped++;Warn(relative+": 읽는 중 파일 변경, 다시 검색하세요.");continue;}
                int room=MaxChunks-all.Count;
                if(item.Chunks.Length>room){all.AddRange(item.Chunks.Take(room));limited=true;globalLimit=true;}
                else{all.AddRange(item.Chunks);next[path]=item;}
                if(item.Warning!=""){Warn(item.Warning);if(item.Chunks.Length==0)skipped++;}
                if(item.Warning.Contains("추출 한도 초과",StringComparison.Ordinal))limited=true;
                stats.Add(new(relative,item.BlankParts,item.Warning,Math.Min(room,item.Chunks.Length)));
            }catch(OperationCanceledException){throw;}
            catch{skipped++;Warn(relative+": 읽기 실패(파일 형식·암호·접근 권한 확인)");}
        }
        if(globalLimit)Warn($"색인 한도({MaxFiles}개 파일/{MaxChunks}개 단락) 도달. 폴더를 분리하세요.");
        var items=all.ToArray();
        var info=new GuidelineIndexInfo(files,items.Length,reused,read,skipped,limited,warnings.ToArray(),DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"),persistenceRoot!=null,FileStats:stats.ToArray());
        ct.ThrowIfCancellationRequested();
        // Commit only after the encrypted snapshot is written successfully.
        SaveSnapshot(root,items,info,ct);
        Install(root,items,next,info);
        return info;
    }
    public Task<GuidelineIndexInfo> BuildAsync(string folder,bool force,CancellationToken ct)=>Task.Run(()=>{lock(gate)return Refresh(folder,ct,force);},ct);
    public Task<GuidelineIndexInfo?> StatusAsync(string folder,CancellationToken ct)=>Task.Run(()=>{
        lock(gate){var root=ValidateRoot(folder);return LoadSnapshot(root,ct)?ReusedInfo():null;}
    },ct);
    public Task<GuidelineSearch> SearchAsync(string folder,string query,CancellationToken ct,DocumentIntent? intent=null)=>Task.Run(()=>{
        lock(gate){
            var root=ValidateRoot(folder);
            var info=LoadSnapshot(root,ct)?ReusedInfo():Refresh(root,ct,false);
            var profile=new GuidelineProfile(query,intent);
            var terms=profile.Anchors.SelectMany(Tokens).Concat(Tokens(query)).Distinct().Take(160).ToArray();
            var expanded=profile.Expanded.Concat(profile.FocusTopics.SelectMany(g=>g)).SelectMany(Tokens).Distinct().Where(t=>!terms.Contains(t)).Take(100).ToArray();
            var hits=new Dictionary<int,(double Score,int Matches)>();
            var allowedByFile=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            bool Allowed(string file){
                if(!allowedByFile.TryGetValue(file,out bool allowed))allowedByFile[file]=allowed=profile.AllowsFile(file);
                return allowed;
            }
            void Accumulate(string term,double factor,bool direct){
                ct.ThrowIfCancellationRequested();
                if(!postings.TryGetValue(term,out var list))return;
                double weight=Math.Log(1+(chunks.Length-list.Count+0.5)/(list.Count+0.5))*(term.Length>=3?1.3:1)*factor;
                foreach(int i in list){if(!Allowed(chunks[i].File))continue;hits.TryGetValue(i,out var h);hits[i]=(h.Score+weight,h.Matches+(direct?1:0));}
            }
            foreach(var term in terms)Accumulate(term,1,true);
            foreach(var term in expanded)Accumulate(term,0.28,false);
            var priorityByFile=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var ranked=new List<(Chunk Item,double Score,int Tier,int Index)>();
            var phrase=GuidelineProfile.Compact(query);
            foreach(var h in hits){
                ct.ThrowIfCancellationRequested();
                var c=chunks[h.Key];var compact=GuidelineProfile.Compact(c.Text);
                int exact=profile.Anchors.Count(t=>compact.Contains(t,StringComparison.Ordinal));
                int alias=profile.Expanded.Count(t=>compact.Contains(t,StringComparison.Ordinal));
                // A filename is never enough. Known topics need a direct concept or a controlled alias in the text.
                if(!ReviewHints.TopicMatches(c.Text,profile.FocusTopics))continue;
                if(profile.FocusTopics.Length==0&&profile.Anchors.Length>0&&exact==0&&alias==0)continue;
                if(profile.FocusMulti&&(!profile.ExplicitDomains.Contains(profile.FileDomain(c.File))||
                    !ReviewHints.HasAny(compact,"변동","변경","환수","반환","과오지급","과다지급","소급","증액","감액","정산")))continue;
                if(profile.FocusTopics.Length==0&&profile.Anchors.Length==0&&h.Value.Matches<Math.Min(2,terms.Length))continue;
                if(!priorityByFile.TryGetValue(c.File,out int priority))priorityByFile[c.File]=priority=profile.Priority(c.File);
                
                if(profile.FocusLivelihood&&(priority==0||!compact.Contains("생계급여",StringComparison.Ordinal)||
                    !(compact.Contains("소득인정액",StringComparison.Ordinal)||compact.Contains("선정기준",StringComparison.Ordinal)||compact.Contains("급여액",StringComparison.Ordinal))))continue;
                double score=h.Value.Score+exact*8+alias*2;
                if(phrase.Length is >= 3 and <= 60&&compact.Contains(phrase,StringComparison.Ordinal))score+=12;
                // Direct evidence in a core guide is first; related guide aliases remain eligible.
                int tier=priority>0?(exact>0?priority+2:priority):0;
                ranked.Add((c,score,tier,h.Key));
            }
            var ordered=ranked.OrderByDescending(h=>h.Tier).ThenByDescending(h=>h.Score).ThenBy(h=>h.Index).ToArray();
            var candidates=new List<Chunk>();
            bool Add(Chunk c){
                if(candidates.Any(x=>x.Text==c.Text))return false;
                if(candidates.Any(x=>x.File.Equals(c.File,StringComparison.OrdinalIgnoreCase)&&x.Location.Split(" · 문자 ",StringSplitOptions.None)[0]==c.Location.Split(" · 문자 ",StringSplitOptions.None)[0]))return false;
                candidates.Add(c);return true;
            }
            // First pass: best relevant occurrence per file. Then fill depth, with a per-file cap while other guides compete.
            foreach(var group in ordered.GroupBy(h=>h.Item.File,StringComparer.OrdinalIgnoreCase)){
                if(candidates.Count>=30)break;
                foreach(var h in group)if(Add(h.Item))break;
            }
            foreach(var h in ordered){
                if(candidates.Count>=30)break;
                if(candidates.Count(c=>c.File.Equals(h.Item.File,StringComparison.OrdinalIgnoreCase))>=6)continue;
                Add(h.Item);
            }
            // If one guide is the only matching file, allow additional distinct pages instead of artificially truncating it.
            foreach(var h in ordered){
                if(candidates.Count>=30)break;
                Add(h.Item);
            }
            var selected=candidates.Take(profile.FocusLivelihood?4:10).ToArray();
            if(profile.FocusMulti){
                var balanced=new List<Chunk>();
                for(int round=0;round<2;round++)
                    foreach(var domain in profile.ExplicitDomains){
                        var hit=candidates.Where(c=>profile.FileDomain(c.File)==domain).Skip(round).FirstOrDefault();
                        if(hit!=null)balanced.Add(hit);
                    }
                selected=balanced.Take(12).ToArray();
            }
            var evidence=selected.Select((c,i)=>new GuidelineEvidence("G"+(i+1),c.File,c.Location,c.Text,c.Length,c.ModifiedTicks)).ToArray();
            // Do not silently refresh or replace the snapshot. Flag stale references explicitly.
            var stale=evidence.Where(e=>ResolveFile(root,e)==null).Select(e=>e.Id).ToArray();
            if(stale.Length>0)info=info with{Warnings=info.Warnings.Append("색인 이후 원본 변경 또는 삭제 감지: "+string.Join(", ",stale)+". 저장된 이전 발췌문입니다. 최신 자료는 재색인하세요.").ToArray()};
            return new GuidelineSearch(info,evidence,candidates.Count,profile.Domains);
        }
    },ct);
    public static string? ResolveFile(string folder,GuidelineEvidence evidence){
        try{
            var root=ValidateRoot(folder);
            if(Path.IsPathRooted(evidence.File))return null;
            var path=Path.GetFullPath(Path.Combine(root,evidence.File));
            var rel=Path.GetRelativePath(root,path);
            if(rel==".."||rel.StartsWith(".."+Path.DirectorySeparatorChar)||Path.IsPathRooted(rel)||!Supported(path))return null;
            for(string? p=path;p!=null&&!p.Equals(root,StringComparison.OrdinalIgnoreCase);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return null;
            var f=new FileInfo(path);return f.Exists&&f.Length==evidence.Length&&f.LastWriteTimeUtc.Ticks==evidence.ModifiedTicks?path:null;
        }catch{return null;}
    }
}
