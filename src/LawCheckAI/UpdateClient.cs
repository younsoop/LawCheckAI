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
public sealed record UpdateRelease(Version Version,string Tag,bool Preview,string Notes,string Published,long SetupBytes,string? AssetDigest,bool Ready);
public sealed record VerifiedUpdate(string Path,string Sha256);
public sealed class UpdateClient {
    const string Repo="younsoop/LawCheckAI";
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
        return list.OrderByDescending(e=>e.Version).FirstOrDefault()??throw new InvalidOperationException("공개 배포 버전을 찾을 수 없습니다.");
    }
    public static bool AllowedRedirect(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""&&
        uri.Host is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";
    async Task<HttpResponseMessage> Open(Uri uri,CancellationToken ct,bool asset){
        for(int i=0;i<6;i++){
            if(!AllowedRedirect(uri))throw new InvalidOperationException("허용되지 않은 다운로드 주소입니다.");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("LawCheckAI-Updater/1.0");
            request.Headers.Accept.ParseAdd(asset?"application/octet-stream":"application/vnd.github+json");
            var res=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)res.StatusCode is 301 or 302 or 303 or 307 or 308){
                var next=res.Headers.Location;res.Dispose();
                if(next==null||!asset)throw new InvalidOperationException("배포 정보 주소가 변경되었습니다.");
                uri=next.IsAbsoluteUri?next:new Uri(uri,next);continue;
            }
            if(!res.IsSuccessStatusCode){int code=(int)res.StatusCode;res.Dispose();throw new InvalidOperationException($"GitHub 응답 오류 ({code}). 인터넷 연결 및 접근 정책을 확인하세요.");}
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
    public async Task<UpdateRelease> Check(CancellationToken ct){
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var json=await ReadText(new Uri($"https://api.github.com/repos/{Repo}/releases?per_page=100"),4*1024*1024,false,deadline.Token);
        return SelectRelease(json);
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
            return new(file,expected);
        }catch{try{Directory.Delete(folder,true);}catch{}throw;}
    }
    public static void Discard(VerifiedUpdate? update){if(update!=null)try{File.Delete(update.Path);Directory.Delete(Path.GetDirectoryName(update.Path)!);}catch{}}
}
