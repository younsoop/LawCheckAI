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
public record GuidelineEvidence(string Id,string File,string Location,string Text,long Length,long ModifiedTicks);
public record GuidelineIndexInfo(int Files,int Chunks,int Reused,int Read,int Skipped,bool Limited,string[] Warnings,string IndexedAt="",bool Persistent=false,bool SnapshotReused=false);
public record GuidelineSearch(GuidelineIndexInfo Info,GuidelineEvidence[] Sources);
public sealed class GuidelineIndex {
    public static GuidelineIndex Shared {get;}=new(Settings.Root);
    // An optional persistent store is used by the Windows app. In-memory mode is useful for tests.
    readonly string? persistenceRoot;
    public GuidelineIndex(string? persistenceRoot=null){this.persistenceRoot=persistenceRoot;}
    public record SnapshotPiece(string File,string Location,string Text,long Length,long ModifiedTicks);
    public record Snapshot(int Version,string Root,GuidelineIndexInfo Info,SnapshotPiece[] Pieces);
    const int SnapshotVersion=1;
    const long MaxSnapshotBytes=100L*1024*1024;
    static readonly byte[] SnapshotEntropy=Encoding.UTF8.GetBytes("LawCheckAI.GuidelineIndex.v1");
    static readonly JsonSerializerOptions SnapshotJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    GuidelineIndexInfo? storedInfo;
    const int MaxFiles=800,MaxChunks=12000,MaxFileChars=2_000_000,ChunkSize=800,Overlap=130;
    const long MaxFileBytes=100L*1024*1024;
    static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){".pdf",".txt",".md",".docx",".hwpx"};
    static readonly HashSet<string> Stop=new(StringComparer.OrdinalIgnoreCase){"대하여","위하여","관하여","따라","다음","합니다","있는","있습니다","주시기","바랍니다","검토","검증","관련","내용","문서","요청","확인","하여","하는","에서","으로","에게","등을","대상","여부"};
    sealed record Chunk(string File,string Location,string Text,long Length,long ModifiedTicks,HashSet<string> Terms);
    sealed record Cached(long Length,long Ticks,Chunk[] Chunks,string Warning);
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
    static Cached ReadFile(string path,string relative,FileInfo f,CancellationToken ct){
        if(f.Length>MaxFileBytes||((Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md")&&f.Length>20L*1024*1024))return new(f.Length,f.LastWriteTimeUtc.Ticks,[],relative+": 파일 크기 한도 초과 (PDF/문서 100MB, 텍스트 20MB)");
        var list=new List<Chunk>();int chars=0;int omitted=0;bool truncated=false;
        foreach(var part in ReadParts(path,ct)){
            ct.ThrowIfCancellationRequested();
            chars+=part.Text.Length;
            if(chars>MaxFileChars){truncated=true;break;}
            if(string.IsNullOrWhiteSpace(part.Text)||Commands.Sensitive(part.Text)){omitted++;continue;}
            foreach(var piece in Split(part)){
                // Do not index blocks with detected personal identifiers. Never transmit or log document text.
                if(Commands.Sensitive(piece.Text))continue;
                var terms=Tokens(piece.Text);
                if(terms.Count>0)list.Add(new(relative,piece.Location,piece.Text,f.Length,f.LastWriteTimeUtc.Ticks,terms));
                if(list.Count>=MaxChunks){truncated=true;break;}
            }
            if(truncated)break;
        }
        return new(f.Length,f.LastWriteTimeUtc.Ticks,list.ToArray(),truncated?relative+": 추출 한도 초과(일부만 색인)":list.Count==0?relative+": 검색 가능한 텍스트 없음(스캔·암호·민감정보 등 확인)":omitted>0?relative+": 텍스트 없음/민감정보 감지 단락 "+omitted+"개 제외":"");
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
            if(snapshot.Version!=SnapshotVersion||!root.Equals(snapshot.Root,StringComparison.OrdinalIgnoreCase)||snapshot.Pieces.Length>MaxChunks||snapshot.Info.Chunks!=snapshot.Pieces.Length)throw new InvalidDataException();
            var items=new List<Chunk>();
            foreach(var p in snapshot.Pieces){
                ct.ThrowIfCancellationRequested();
                // A stored index is not an authority; validate its format and sensitive-content rule on restore.
                if(p.Text.Length>ChunkSize||Commands.Sensitive(p.Text)||Path.IsPathRooted(p.File)||!Supported(p.File))throw new InvalidDataException();
                var rel=Path.GetRelativePath(root,Path.GetFullPath(Path.Combine(root,p.File)));
                if(rel==".."||rel.StartsWith(".."+Path.DirectorySeparatorChar)||Path.IsPathRooted(rel))throw new InvalidDataException();
                items.Add(new(p.File,p.Location,p.Text,p.Length,p.ModifiedTicks,Tokens(p.Text)));
            }
            // Reconstruct the already-extracted per-file cache and inverted index; do not open original files.
            var files=items.GroupBy(c=>c.File,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>Path.Combine(root,g.Key),g=>new Cached(g.First().Length,g.First().ModifiedTicks,g.ToArray(),""),StringComparer.OrdinalIgnoreCase);
            Install(root,items.ToArray(),files,snapshot.Info);
            return true;
        }catch(OperationCanceledException){throw;}
        catch{throw new InvalidOperationException("저장된 지침 색인을 읽을 수 없습니다. 환경설정에서 전체 다시 색인하세요.");}
        finally{if(plain!=null)CryptographicOperations.ZeroMemory(plain);}
    }
    GuidelineIndexInfo ReusedInfo(){var info=storedInfo??throw new InvalidOperationException("저장 색인 없음");return info with{Read=0,Reused=info.Files,SnapshotReused=true};}
    GuidelineIndexInfo Refresh(string folder,CancellationToken ct,bool force){
        string root=ValidateRoot(folder);
        if(!force)LoadSnapshot(root,ct);
        var old=(!force&&string.Equals(root,currentRoot,StringComparison.OrdinalIgnoreCase))?cache:new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
        var next=new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
        var all=new List<Chunk>();var warnings=new List<string>();int reused=0,read=0,skipped=0,files=0;bool limited=false;
        void Warn(string text){if(warnings.Count<25)warnings.Add(text);}
        var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System,MaxRecursionDepth=20};
        foreach(var path in Directory.EnumerateFiles(root,"*",options)){
            ct.ThrowIfCancellationRequested();
            if(!Supported(path)){if(Path.GetExtension(path).Equals(".hwp",StringComparison.OrdinalIgnoreCase)){skipped++;Warn(Path.GetRelativePath(root,path)+": HWP는 PDF 또는 HWPX로 변환 필요");}continue;}
            if(files>=MaxFiles||all.Count>=MaxChunks){limited=true;break;}
            files++;
            string relative=Path.GetRelativePath(root,path);
            try{
                var f=new FileInfo(path);long length=f.Length,ticks=f.LastWriteTimeUtc.Ticks;
                Cached item;
                if(old.TryGetValue(path,out var cached)&&cached.Length==length&&cached.Ticks==ticks){item=cached;reused++;}
                else{item=ReadFile(path,relative,f,ct);read++;}
                f.Refresh();
                if(!f.Exists||f.Length!=length||f.LastWriteTimeUtc.Ticks!=ticks){skipped++;Warn(relative+": 읽는 중 파일 변경, 다시 검색하세요.");continue;}
                int room=MaxChunks-all.Count;
                if(item.Chunks.Length>room){all.AddRange(item.Chunks.Take(room));limited=true;}
                else{all.AddRange(item.Chunks);next[path]=item;}
                if(item.Warning!=""){Warn(item.Warning);if(item.Chunks.Length==0)skipped++;}
            }catch(OperationCanceledException){throw;}
            catch{skipped++;Warn(relative+": 읽기 실패(파일 형식·암호·접근 권한 확인)");}
        }
        if(limited)Warn($"색인 한도({MaxFiles}개 파일/{MaxChunks}개 단락) 도달. 폴더를 분리하세요.");
        var items=all.ToArray();
        var info=new GuidelineIndexInfo(files,items.Length,reused,read,skipped,limited,warnings.ToArray(),DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"),persistenceRoot!=null);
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
    public Task<GuidelineSearch> SearchAsync(string folder,string query,CancellationToken ct)=>Task.Run(()=>{
        lock(gate){
            var root=ValidateRoot(folder);
            var info=LoadSnapshot(root,ct)?ReusedInfo():Refresh(root,ct,false);
            var terms=Tokens(query).Take(160).ToArray();
            var hits=new Dictionary<int,(double Score,int Matches)>();
            foreach(var term in terms){
                ct.ThrowIfCancellationRequested();
                if(!postings.TryGetValue(term,out var list))continue;
                double weight=Math.Log(1+(chunks.Length-list.Count+0.5)/(list.Count+0.5))*(term.Length>=3?1.3:1);
                foreach(int i in list){hits.TryGetValue(i,out var h);hits[i]=(h.Score+weight,h.Matches+1);}
            }
            var ranked=hits.Where(h=>h.Value.Matches>=Math.Min(2,terms.Length))
                .OrderByDescending(h=>h.Value.Score).ThenByDescending(h=>h.Value.Matches);
            var selected=new List<Chunk>();
            foreach(var h in ranked){
                var c=chunks[h.Key];
                // Avoid duplicate passages, and preserve diversity across sources/locations when possible.
                if(selected.Any(x=>x.Text==c.Text)||selected.Count(x=>x.File==c.File&&x.Location.Split('·')[0].Trim()==c.Location.Split('·')[0].Trim())>=2)continue;
                selected.Add(c);if(selected.Count>=5)break;
            }
            var evidence=selected.Select((c,i)=>new GuidelineEvidence("G"+(i+1),c.File,c.Location,c.Text,c.Length,c.ModifiedTicks)).ToArray();
            // Do not silently refresh or replace the snapshot. Flag stale references explicitly.
            var stale=evidence.Where(e=>ResolveFile(root,e)==null).Select(e=>e.Id).ToArray();
            if(stale.Length>0)info=info with{Warnings=info.Warnings.Append("색인 이후 원본 변경 또는 삭제 감지: "+string.Join(", ",stale)+". 저장된 이전 발췌문입니다. 최신 자료는 재색인하세요.").ToArray()};
            return new GuidelineSearch(info,evidence);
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
