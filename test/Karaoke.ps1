param($Compiler="C:\Program Files\Windhawk\Compiler\bin\clang++.exe")
$ErrorActionPreference="Stop"
$s=[IO.File]::ReadAllText("$PSScriptRoot/../src/Island.cpp")
function Slice-Code($a,$b){$i=$s.IndexOf($a);$s.Substring($i,$s.IndexOf($b,$i)-$i)}
$types=Slice-Code 'struct LyricsWord {' '// Immutable, shared lyric lines'
$parse=Slice-Code 'std::vector<LyricsLine> ParseSyncedLyrics(' '// LRCLIB'
$timing=Slice-Code 'namespace KaraokeTiming {' 'inline float LitCharsToX'
$code=@"
#include <algorithm>
#include <cassert>
#include <string>
#include <vector>
#include <cwctype>
#include <cmath>
#include <cstdint>
$types
$parse
$timing
}
int main(){
    auto lines=ParseSyncedLyrics(L"[00:01.00]<00:01.000>Go <00:02.50>on<00:03.000>\r\n[00:03.6]Next line");
    assert(lines.size()==2 && lines[1].timeMs==3600);
    auto& l=lines[0];
    assert(l.text==L"Go on" && l.words.size()==2 && l.endMs==3000);
    auto lit=[&](int t){return KaraokeTiming::LitChars(l,3600,.30,t);};
    assert(lit(999)==0 && lit(1750)==1 && lit(2500)==3 && lit(2750)==4 && lit(3000)==5);
    assert(lit(1750)==1 && lit(1750)==1 && lit(0)==0);
    for(int i=1;i<=3600;i++) assert(lit(i)>=lit(i-1));
}
"@
$stem=Join-Path $env:TEMP ("luma-timing-"+[guid]::NewGuid())
try{
 [IO.File]::WriteAllText("$stem.cpp",$code)
 & $Compiler -static -std=c++20 "$stem.cpp" -o "$stem.exe"
 if($LASTEXITCODE){throw "compile"}
 & "$stem.exe"
 if($LASTEXITCODE){throw "timing"}
 "Karaoke timing OK"
}finally{Remove-Item -LiteralPath "$stem.cpp","$stem.exe" -ErrorAction SilentlyContinue}
