using System;
using System.Linq;
namespace LawCheckAI;

// The same canonical names are used by stored settings and the native registration layer.
public readonly record struct HotkeySpec(string Name,uint Modifiers,uint Key){
    public static string[] Defaults()=>new[]{"Ctrl+Shift+F9","Ctrl+Shift+F10","Ctrl+Shift+F11"};
    public static bool TryParse(string? name,out HotkeySpec spec){
        spec=default;
        if(string.IsNullOrWhiteSpace(name))return false;
        var parts=name.Split('+');
        if(parts.Length<2||parts.Length>4)return false;
        var prefix=string.Join("+",parts.Take(parts.Length-1));
        uint mod=prefix switch{"Ctrl"=>2u,"Alt"=>1u,"Shift"=>4u,"Ctrl+Alt"=>3u,"Ctrl+Shift"=>6u,"Alt+Shift"=>5u,"Ctrl+Alt+Shift"=>7u,_=>0u};
        if(mod==0)return false;
        var key=parts[^1];uint vk=0;
        if(key.StartsWith("F",StringComparison.Ordinal)&&int.TryParse(key.AsSpan(1),out int f)&&f>=1&&f<=11&&key=="F"+f)vk=(uint)(0x70+f-1);
        else if(key.Length==1&&((key[0]>='A'&&key[0]<='Z')||(key[0]>='0'&&key[0]<='9'))&&(mod==3||mod==5||mod==6||mod==7))vk=key[0];
        if(vk==0)return false;
        spec=new(name,mod|0x4000,vk);return true;
    }
    public static HotkeySpec[] ParseSet(string[]? names){
        if(names==null||names.Length!=3)throw new InvalidOperationException("단축키 3개를 지정하세요.");
        var specs=new HotkeySpec[3];
        for(int i=0;i<3;i++)if(!TryParse(names[i],out specs[i]))throw new InvalidOperationException("지원하지 않는 단축키: "+names[i]+". 문자와 숫자는 보조키 2개 이상을 선택하세요.");
        if(specs.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=3)throw new InvalidOperationException("같은 단축키를 두 기능에 지정할 수 없습니다.");
        return specs;
    }
    public static string[] Normalize(string[]? names){try{return ParseSet(names).Select(x=>x.Name).ToArray();}catch{return Defaults();}}
}
