using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
namespace LawCheckAI;

public record CorrectionRange(int Start,int Length);

// Compare the accepted text, not the AI's description of its changes.
// The bounded Myers diff operates on text elements, preserving Hangul and surrogate pairs.
public static class CorrectionDiff {
    public static CorrectionRange[] Compare(string original,string corrected){
        if(string.IsNullOrEmpty(corrected)||original==corrected)return [];
        var a=StringInfo.ParseCombiningCharacters(original);
        var b=StringInfo.ParseCombiningCharacters(corrected);
        string[] Tokens(string s,int[] offsets)=>offsets.Select((start,i)=>s[start..(i+1<offsets.Length?offsets[i+1]:s.Length)].Replace("\r\n","\n").Replace('\r','\n')).ToArray();
        var x=Tokens(original,a);var y=Tokens(corrected,b);
        int p=0,suffix=0;
        while(p<x.Length&&p<y.Length&&x[p]==y[p])p++;
        while(suffix<x.Length-p&&suffix<y.Length-p&&x[x.Length-1-suffix]==y[y.Length-1-suffix])suffix++;
        int n=x.Length-p-suffix,m=y.Length-p-suffix;
        if(n==0&&m==0)return [];
        var flags=new bool[y.Length];var deletions=new List<int>();
        int limit=Math.Min(n+m,256),off=limit+1;
        var v=new int[2*limit+3];Array.Fill(v,-1);v[off+1]=0;
        var trace=new List<int[]>();bool done=false;
        for(int d=0;d<=limit&&!done;d++){
            trace.Add((int[])v.Clone());
            for(int k=-d;k<=d;k+=2){
                int i=k==-d||(k!=d&&v[off+k-1]<v[off+k+1])?v[off+k+1]:v[off+k-1]+1;
                int j=i-k;
                while(i<n&&j<m&&x[p+i]==y[p+j]){i++;j++;}
                v[off+k]=i;
                if(i<n||j<m)continue;
                i=n;j=m;
                for(int step=d;step>0;step--){
                    var prev=trace[step];int diag=i-j;
                    int pk=diag==-step||(diag!=step&&prev[off+diag-1]<prev[off+diag+1])?diag+1:diag-1;
                    int pi=prev[off+pk],pj=pi-pk;
                    while(i>pi&&j>pj){i--;j--;}
                    if(i==pi){j--;flags[p+j]=true;}
                    else{deletions.Add(p+j);}
                    i=pi;j=pj;
                }
                done=true;break;
            }
        }
        if(!done){for(int i=p;i<p+m;i++)flags[i]=true;if(m==0)deletions.Add(p);}
        // Deleted glyphs are absent; highlight the nearest remaining glyph.
        // A changed space also needs a visible marker.
        void MarkNear(int pos){
            if(pos>0&&flags[pos-1]&&!string.IsNullOrWhiteSpace(y[pos-1]))return;
            if(pos<y.Length&&flags[pos]&&!string.IsNullOrWhiteSpace(y[pos]))return;
            for(int i=pos;i<y.Length;i++)if(!string.IsNullOrWhiteSpace(y[i])){flags[i]=true;return;}
            for(int i=pos-1;i>=0;i--)if(!string.IsNullOrWhiteSpace(y[i])){flags[i]=true;return;}
        }
        foreach(int pos in deletions)MarkNear(pos);
        for(int i=0;i<y.Length;i++)if(flags[i]&&string.IsNullOrWhiteSpace(y[i]))MarkNear(i);
        var result=new List<CorrectionRange>();
        for(int i=0;i<flags.Length;){
            if(!flags[i]){i++;continue;}
            int start=b[i];while(i<flags.Length&&flags[i])i++;
            result.Add(new(start,(i<b.Length?b[i]:corrected.Length)-start));
        }
        return result.ToArray();
    }
    public static CorrectionRange[] ForDraft(string draft,string body,CorrectionRange[]? ranges){
        if(string.IsNullOrEmpty(body)||ranges==null||ranges.Length==0)return [];
        if(draft==body)return ranges;
        if(!draft.EndsWith("\n\n2. "+body,StringComparison.Ordinal)&&!draft.EndsWith("에 따라 "+body,StringComparison.Ordinal))return [];
        return Shift(ranges,draft.Length-body.Length);
    }
    public static CorrectionRange[] Shift(CorrectionRange[]? ranges,int offset)=>
        ranges?.Select(r=>new CorrectionRange(r.Start+offset,r.Length)).ToArray()??[];
    public static IEnumerable<(string Text,bool Changed)> Segments(string text,CorrectionRange[]? ranges){
        int pos=0;
        foreach(var r in ranges??[]){
            if(r.Start<pos||r.Length<=0||r.Start>text.Length-r.Length)continue;
            if(r.Start>pos)yield return (text[pos..r.Start],false);
            yield return (text.Substring(r.Start,r.Length),true);
            pos=r.Start+r.Length;
        }
        if(pos<text.Length)yield return (text[pos..],false);
    }
}
