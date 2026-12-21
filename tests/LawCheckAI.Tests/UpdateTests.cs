using LawCheckAI;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

public static class UpdateTests {
    static void Assert(bool yes,string name){if(!yes)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
    static object Release(string tag,bool draft=false,bool preview=true,bool valid=true)=>new{
        tag_name=tag,draft,prerelease=preview,body="변경 내역",published_at="2026-12-21",
        assets=new[]{new{name="LawCheckAI_Setup.exe",state="uploaded",size=3,browser_download_url=(valid?"https://github.com/younsoop/LawCheckAI":"https://example.com")+"/releases/download/"+tag+"/LawCheckAI_Setup.exe"},new{name="SHA256SUMS.txt",state="uploaded",size=90,browser_download_url="https://github.com/younsoop/LawCheckAI/releases/download/"+tag+"/SHA256SUMS.txt"}}
    };
    static async Task Rejected(Func<Task> action,string name){try{await action();}catch(InvalidOperationException){Assert(true,name);return;}throw new Exception("FAIL "+name);}
    public static async Task Run(){
        var json=JsonSerializer.Serialize(new[]{Release("v0.5.9"),Release("v0.5.10"),Release("v9.0.0",true),Release("v7.0.0-beta")});
        var release=UpdateClient.SelectRelease(json);
        Assert(release.Version==new Version(0,5,10)&&release.Preview&&release.Ready&&release.Notes=="변경 내역","semantic version, draft excluded, preview notes");
        Assert(UpdateClient.TagVersion("v0.5.01")==null&&UpdateClient.TagVersion("v0.5.4/../etc")==null,"unsafe tags rejected");
        Assert(!UpdateClient.SelectRelease(JsonSerializer.Serialize(new[]{Release("v0.5.10",valid:false)})).Ready,"unexpected asset URL rejected");
        Assert(UpdateClient.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/test"))&&!UpdateClient.AllowedRedirect(new Uri("https://github.com.evil.test/file"))&&!UpdateClient.AllowedRedirect(new Uri("http://github.com/file"))&&!UpdateClient.AllowedRedirect(new Uri("https://github.com:123/file")),"HTTPS trusted redirect restriction");
        byte[] data=[1,2,3];string sha=Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var fake=new FakeHandler(json,sha,data);
        using var http=new HttpClient(fake);var client=new UpdateClient(http);
        var checkedRelease=await client.Check(CancellationToken.None);
        Assert(fake.RawCalls==1&&fake.ApiCalls==1,"API fallback when static manifest missing");
        fake.Manifest=JsonSerializer.Serialize(new{schema=1,repository="younsoop/LawCheckAI",tag="v0.5.10",prerelease=true,published="2026-12-21",notes="정적 정보",setupBytes=3,sha256=sha});
        fake.ApiCode=HttpStatusCode.Forbidden;
        var staticRelease=await client.Check(CancellationToken.None);
        Assert(staticRelease.Version==checkedRelease.Version&&staticRelease.AssetDigest==sha&&staticRelease.Notes=="정적 정보"&&fake.ApiCalls==2,"static update works when REST API returns 403");
        fake.Manifest="{\"schema\":99}";
        fake.ApiCode=HttpStatusCode.OK;
        Assert((await client.Check(CancellationToken.None)).Version==checkedRelease.Version&&fake.ApiCalls==3,"invalid manifest falls back to API");
        fake.Manifest=null;fake.ApiCode=HttpStatusCode.Forbidden;
        bool denied=false;try{await client.Check(CancellationToken.None);}catch(InvalidOperationException ex){denied=ex.Message.Contains("HTTP 403")&&ex.Message.Contains("HTTP 404");}
        Assert(denied,"both channels denied show separate diagnostic statuses");
        fake.ApiCode=HttpStatusCode.OK;
        fake.Manifest=JsonSerializer.Serialize(new{schema=1,repository="younsoop/LawCheckAI",tag="v0.5.9",prerelease=true,published="2026-12-21",notes="old",setupBytes=3,sha256=sha});
        var refreshed=await client.Check(CancellationToken.None);
        Assert(refreshed.Version==new Version(0,5,10)&&refreshed.Verification.Contains("0.5.9")&&fake.FreshRaw&&fake.FreshApi,"stale manifest compared with REST, fresh cache keys");
        fake.Manifest=JsonSerializer.Serialize(new{schema=1,repository="younsoop/LawCheckAI",tag="v0.5.10",prerelease=true,published="2026-12-21",notes="conflict",setupBytes=4,sha256=sha});
        await Rejected(async()=>{await client.Check(CancellationToken.None);},"conflicting same-version metadata blocks installation");

        var update=await client.Download(checkedRelease,null,CancellationToken.None);
        try{Assert(File.ReadAllBytes(update.Path).SequenceEqual(data)&&update.Sha256==sha&&update.Version==checkedRelease.Version,"download size, version and SHA-256 verification");}
        finally{UpdateClient.Discard(update);}
        Assert(!File.Exists(update.Path),"discard removes verified package");
        fake.Hash=new string('0',64);
        await Rejected(async()=>{await client.Download(checkedRelease,null,CancellationToken.None);},"tampered package rejected");
        fake.Hash=sha;fake.Redirect=true;
        await Rejected(async()=>{await client.Download(checkedRelease,null,CancellationToken.None);},"untrusted redirect rejected before download");
        fake.Redirect=false;
        await Rejected(async()=>{await client.Download(checkedRelease with{AssetDigest=new string('a',64)},null,CancellationToken.None);},"API digest conflict rejected");
        await Rejected(async()=>{await client.Download(checkedRelease with{Ready=false},null,CancellationToken.None);},"missing assets rejected");
        bool duplicate=false;try{UpdateClient.SetupHash(sha+"  LawCheckAI_Setup.exe\n"+sha+"  LawCheckAI_Setup.exe");}catch(InvalidOperationException){duplicate=true;}
        Assert(duplicate,"duplicate checksum rejected");
    }
    sealed class FakeHandler(string json,string hash,byte[] data):HttpMessageHandler {
        public string Hash=hash;public bool Redirect;public string? Manifest;public HttpStatusCode ApiCode=HttpStatusCode.OK;public int RawCalls,ApiCalls;public bool FreshRaw,FreshApi;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var uri=req.RequestUri!;HttpResponseMessage res=new(HttpStatusCode.OK);
            if(uri.Host=="raw.githubusercontent.com"){RawCalls++;FreshRaw=uri.Query.Contains("_lc=");if(Manifest==null){res.StatusCode=HttpStatusCode.NotFound;res.Content=new StringContent("");}else res.Content=new StringContent(Manifest);}
            else if(uri.Host=="api.github.com"){ApiCalls++;FreshApi=uri.Query.Contains("_lc=");res.StatusCode=ApiCode;res.Content=new StringContent(json);}
            else if(uri.AbsolutePath.EndsWith("SHA256SUMS.txt"))res.Content=new StringContent(Hash+"  LawCheckAI_Setup.exe\n");
            else if(Redirect){res.StatusCode=HttpStatusCode.Redirect;res.Headers.Location=new Uri("https://example.com/malicious.exe");}
            else if(uri.Host=="github.com")res.Content=new ByteArrayContent(data);
            else throw new Exception("Unexpected host");
            return Task.FromResult(res);
        }
    }
}
