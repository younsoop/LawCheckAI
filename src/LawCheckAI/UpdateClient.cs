using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net.Http;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LawCheckAI;
public sealed record UpdateRelease(Version Version,string Tag,bool Preview,string Notes,string Published,long SetupBytes,string? AssetDigest,bool Ready,string Verification="");
public sealed record VerifiedUpdate(string Path,string Sha256,Version Version);
public sealed class UpdateClient {
    const string Repo="younsoop/LawCheckAI";
    static readonly Uri ManifestUri=new($"https://raw.githubusercontent.com/{Repo}/main/update-manifest.json");
    static readonly Uri ReleasesUri=new($"https://api.github.com/repos/{Repo}/releases?per_page=100");
    public const string SetupName="LawCheckAI_Setup.exe";
    const long MaxSetup=250L*1024*1024;
    static readonly HttpClient Shared=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
    readonly HttpClient http;
    public UpdateClient(HttpClient? test=null){http=test??Shared;}
    static string Str(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    static bool Flag(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.True;
    public static Version? TagVersion(string tag){
        if(!Regex.IsMatch(tag,@"^v(?:0|[1-9]\d{0,5})\.(?:0|[1-9]\d{0,5})\.(?:0|[1-9]\d{0,5})$"))return null;
        return Version.TryParse(tag.AsSpan(1),out var v)?v:null;
    }
    static Uri AssetUri(string tag,string name){
        if(TagVersion(tag)==null||name is not (SetupName or "SHA256SUMS.txt"))throw new InvalidOperationException("배포 정보 오류");
        return new Uri($"https://github.com/{Repo}/releases/download/{tag}/{name}");
    }
    static string? Digest(string raw)=>Regex.IsMatch(raw,@"^sha256:[0-9a-fA-F]{64}$")?raw[7..].ToLowerInvariant():null;
    static bool AssetValid(JsonElement asset,string tag,string name)=>Str(asset,"name")==name&&Str(asset,"state")=="uploaded"&&Str(asset,"browser_download_url")==AssetUri(tag,name).AbsoluteUri;
    static string Plain(string raw)=>new string(raw.Take(24000).Where(c=>!char.IsControl(c)||c is '\r' or '\n' or '\t').ToArray()).Replace("\r\n","\n").Replace("\r","\n");
    public static UpdateRelease SelectRelease(string json){
        using var doc=JsonDocument.Parse(json);
        if(doc.RootElement.ValueKind!=JsonValueKind.Array)throw new InvalidOperationException("배포 목록을 확인할 수 없습니다.");
        var list=new List<UpdateRelease>();
        foreach(var e in doc.RootElement.EnumerateArray()){
            if(Flag(e,"draft"))continue;
            var tag=Str(e,"tag_name");var version=TagVersion(tag);if(version==null)continue;
            long size=0;string? digest=null;bool sums=false;int setups=0,hashes=0;
            if(e.TryGetProperty("assets",out var a)&&a.ValueKind==JsonValueKind.Array)
                foreach(var f in a.EnumerateArray()){
                    if(Str(f,"name")==SetupName){setups++;if(AssetValid(f,tag,SetupName)&&f.TryGetProperty("size",out var n)&&n.ValueKind==JsonValueKind.Number&&n.TryGetInt64(out var s)&&s>0&&s<=MaxSetup){size=s;digest=Digest(Str(f,"digest"));}}
                    if(Str(f,"name")=="SHA256SUMS.txt"){hashes++;if(AssetValid(f,tag,"SHA256SUMS.txt"))sums=true;}
                }
            list.Add(new(version,tag,Flag(e,"prerelease"),Plain(Str(e,"body")),Str(e,"published_at"),size,digest,size>0&&sums&&setups==1&&hashes==1));
        }
        return list.OrderByDescending(e=>e.Ready).ThenByDescending(e=>e.Version).FirstOrDefault()??throw new InvalidOperationException("공개 배포 버전을 찾을 수 없습니다.");
    }
    public static UpdateRelease SelectManifest(string json){
        using var doc=JsonDocument.Parse(json);var e=doc.RootElement;
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty("schema",out var schema)||schema.ValueKind!=JsonValueKind.Number||!schema.TryGetInt32(out var n)||n!=1||Str(e,"repository")!=Repo)
            throw new InvalidOperationException("업데이트 정보 형식 또는 저장소가 다릅니다.");
        var tag=Str(e,"tag");var version=TagVersion(tag);var sha=Str(e,"sha256");
        if(version==null||!Regex.IsMatch(sha,@"^[0-9a-fA-F]{64}$")||!e.TryGetProperty("setupBytes",out var len)||len.ValueKind!=JsonValueKind.Number||!len.TryGetInt64(out var size)||size<=0||size>MaxSetup||
           !e.TryGetProperty("prerelease",out var preview)||preview.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidOperationException("업데이트 파일의 버전 또는 검증 정보가 올바르지 않습니다.");
        return new(version,tag,preview.GetBoolean(),Plain(Str(e,"notes")),Str(e,"published"),size,sha.ToLowerInvariant(),true);
    }
    public static bool AllowedRedirect(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""&&
        uri.Host is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";
    static bool IsManifest(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""&&
        uri.Host==ManifestUri.Host&&uri.AbsolutePath==ManifestUri.AbsolutePath;
    static Uri Fresh(Uri uri){
        var b=new UriBuilder(uri);b.Query=(b.Query.Length>1?b.Query[1..]+"&":"")+"_lc="+Guid.NewGuid().ToString("N");
        return b.Uri;
    }
    async Task<HttpResponseMessage> Open(Uri uri,CancellationToken ct,bool asset){
        for(int i=0;i<6;i++){
            if(!AllowedRedirect(uri)&&!(!asset&&IsManifest(uri)))throw new InvalidOperationException("허용되지 않은 다운로드 주소입니다.");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("LawCheckAI-Updater/1.0");
            request.Headers.Accept.ParseAdd(asset?"application/octet-stream":IsManifest(uri)?"application/json":"application/vnd.github+json");
            if(!asset)request.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoCache=true,NoStore=true,MaxAge=TimeSpan.Zero};
            var res=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)res.StatusCode is 301 or 302 or 303 or 307 or 308){
                var next=res.Headers.Location;res.Dispose();
                if(next==null||!asset)throw new InvalidOperationException("배포 정보 주소가 변경되었습니다.");
                uri=next.IsAbsoluteUri?next:new Uri(uri,next);continue;
            }
            if(!res.IsSuccessStatusCode){
                int code=(int)res.StatusCode;
                bool rate=res.Headers.TryGetValues("X-RateLimit-Remaining",out var remaining)&&remaining.Contains("0");
                res.Dispose();
                throw new InvalidOperationException($"{uri.Host} HTTP {code}"+(rate?" · API 요청 한도 소진":""));
            }
            return res;
        }
        throw new InvalidOperationException("다운로드 주소 이동 횟수 초과");
    }
    async Task<string> ReadText(Uri uri,int limit,bool asset,CancellationToken ct){
        using var res=await Open(uri,ct,asset);
        if(res.Content.Headers.ContentLength>limit)throw new InvalidOperationException("배포 정보 크기 초과");
        using var input=await res.Content.ReadAsStreamAsync(ct);
        using var bytes=new MemoryStream();byte[] buf=new byte[8192];
        int n;while((n=await input.ReadAsync(buf,ct))>0){if(bytes.Length+n>limit)throw new InvalidOperationException("배포 정보 크기 초과");bytes.Write(buf,0,n);}
        return Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
    }
    static string Reason(Exception ex)=>ex switch{
        OperationCanceledException=>"응답 시간 초과",
        HttpRequestException=>"네트워크 또는 HTTPS 연결 실패",
        InvalidOperationException=>ex.Message,
        JsonException=>"배포 정보 JSON 형식 오류",
        IOException=>"데이터 읽기 실패",
        _=>"배포 정보 확인 실패"
    };
    public async Task<UpdateRelease> Check(CancellationToken ct){
        // Independently validate both channels. Fresh URLs prevent stale reverse-proxy/CDN responses;
        // no token is needed, and REST 403/429 does not break the static channel.
        async Task<(UpdateRelease? Release,string Error)> Query(Uri uri,bool manifest){
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(manifest?12:18));
            try{
                string json=await ReadText(Fresh(uri),manifest?256*1024:4*1024*1024,false,deadline.Token);
                return (manifest?SelectManifest(json):SelectRelease(json),"");
            }catch(Exception ex) when(ex is HttpRequestException or InvalidOperationException or JsonException or IOException or OperationCanceledException){
                ct.ThrowIfCancellationRequested();return (null,Reason(ex));
            }
        }
        var rawTask=Query(ManifestUri,true);var apiTask=Query(ReleasesUri,false);
        await Task.WhenAll(rawTask,apiTask);
        var raw=await rawTask;var api=await apiTask;
        ct.ThrowIfCancellationRequested();
        if(raw.Release==null&&api.Release==null)throw new InvalidOperationException("버전 정보 파일: "+raw.Error+"\nGitHub API: "+api.Error+"\n\n인터넷 연결 및 기관 접근 정책을 확인하세요.");
        string checkedAt=DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
        if(raw.Release==null)return api.Release! with{Verification="GitHub API 확인; 정적 정보: "+raw.Error+" · "+checkedAt};
        if(api.Release==null)return raw.Release with{Verification="정적 정보 확인; GitHub API: "+api.Error+" · "+checkedAt};
        var m=raw.Release;var a=api.Release;
        if(m.Version==a.Version&&m.Ready&&a.Ready){
            if(m.SetupBytes!=a.SetupBytes||(a.AssetDigest!=null&&!HashMatches(m.AssetDigest!,a.AssetDigest)))
                throw new InvalidOperationException("동일 버전의 두 배포 경로에서 설치파일 검증 정보가 다릅니다. 잠시 후 다시 확인하세요.");
            return m with{Verification="정적 정보와 GitHub API 일치 · "+checkedAt};
        }
        // Prefer a complete, installable release; never downgrade the installed app.
        var selected=new[]{m,a}.OrderByDescending(x=>x.Ready).ThenByDescending(x=>x.Version).First();
        return selected with{Verification="정적 "+m.Version+" / GitHub API "+a.Version+" · 설치 가능한 버전 비교 · "+checkedAt};
    }
    public static string SetupHash(string text){
        var matches=Regex.Matches(text,@"(?m)^([0-9a-fA-F]{64})[ \t]+\*?LawCheckAI_Setup\.exe[ \t]*\r?$");
        if(matches.Count!=1)throw new InvalidOperationException("설치파일의 SHA-256 검증 정보가 없거나 중복됩니다.");
        return matches[0].Groups[1].Value.ToLowerInvariant();
    }
    public static bool HashMatches(string expected,string actual)=>Regex.IsMatch(expected,@"^[0-9a-fA-F]{64}$")&&string.Equals(expected,actual,StringComparison.OrdinalIgnoreCase);
    public async Task<VerifiedUpdate> Download(UpdateRelease release,IProgress<int>? progress,CancellationToken ct){
        if(!release.Ready||release.SetupBytes<=0||release.SetupBytes>MaxSetup||TagVersion(release.Tag)!=release.Version)throw new InvalidOperationException("설치 가능한 배포파일이 없습니다.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(15));var token=deadline.Token;
        var expected=SetupHash(await ReadText(AssetUri(release.Tag,"SHA256SUMS.txt"),64*1024,true,token));
        if(release.AssetDigest!=null&&!HashMatches(expected,release.AssetDigest))throw new InvalidOperationException("GitHub 자산 해시와 배포 체크섬이 다릅니다.");
        var folder=Path.Combine(Path.GetTempPath(),"LawCheckAI-update-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var file=Path.Combine(folder,SetupName);
        try{
            using var res=await Open(AssetUri(release.Tag,SetupName),token,true);
            if(res.Content.Headers.ContentLength is long len&&len!=release.SetupBytes)throw new InvalidOperationException("설치파일 크기가 배포 정보와 다릅니다.");
            using(var input=await res.Content.ReadAsStreamAsync(token))
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256)){
                byte[] buf=new byte[65536];long count=0;int n,last=-1;
                while((n=await input.ReadAsync(buf,token))>0){
                    count+=n;if(count>release.SetupBytes)throw new InvalidOperationException("설치파일 크기 초과");
                    await output.WriteAsync(buf.AsMemory(0,n),token);hash.AppendData(buf,0,n);
                    int percent=(int)(count*100/release.SetupBytes);if(percent!=last){progress?.Report(percent);last=percent;}
                }
                if(count!=release.SetupBytes||!HashMatches(expected,Convert.ToHexString(hash.GetHashAndReset())))throw new InvalidOperationException("설치파일 크기 또는 SHA-256 검증 실패. 설치하지 않습니다.");
            }
            token.ThrowIfCancellationRequested();
            // Preserve Windows' downloaded-file security warning for the unsigned setup.
            if(OperatingSystem.IsWindows())File.WriteAllText(file+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
            return new(file,expected,release.Version);
        }catch{try{Directory.Delete(folder,true);}catch{}throw;}
    }
    public static void Discard(VerifiedUpdate? update){if(update!=null)try{File.Delete(update.Path);Directory.Delete(Path.GetDirectoryName(update.Path)!);}catch{}}
}
