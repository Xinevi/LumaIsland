// MIT. Per-user persistence adapter for the upstream renderer.
#pragma once
#define Wh_Log(...) ((void)0)
#define WH_MOD_VERSION L"1.0.6"
static constexpr wchar_t cfgKey[]=LR"(Software\LumaIsland\Settings)";
static constexpr wchar_t optKey[]=LR"(Software\LumaIsland\Options)";
static std::wstring AppFile(PCWSTR name){
    wchar_t path[32768]{};
    DWORD n=GetModuleFileNameW(nullptr,path,32768);
    if(!n||n>=32768)return {};
    std::wstring s(path,n);s.resize(s.find_last_of(L"\\/")+1);
    return s+name;
}
static bool Wh_GetModStoragePath(wchar_t* dest,size_t cap){
    PWSTR data=nullptr;
    if(FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData,0,nullptr,&data)))return false;
    std::wstring path=std::wstring(data)+L"\\LumaIsland\\Data";CoTaskMemFree(data);
    if(path.size()>=cap)return false;
    int ec=SHCreateDirectoryExW(nullptr,path.c_str(),nullptr);
    if(ec!=0&&ec!=ERROR_ALREADY_EXISTS)return false;
    wcscpy_s(dest,cap,path.c_str());return true;
}
static int readInt(PCWSTR key,PCWSTR name,int def){
    DWORD n=sizeof(int);int value;
    return RegGetValueW(HKEY_CURRENT_USER,key,name,RRF_RT_REG_DWORD,nullptr,&value,&n)==0?value:def;
}
static int Wh_GetIntSetting(PCWSTR n){return readInt(cfgKey,n,0);}
static int Wh_GetIntValue(PCWSTR n,int d=0){return readInt(optKey,n,d);}
static bool Wh_SetIntValue(PCWSTR n,int value){
    return RegSetKeyValueW(HKEY_CURRENT_USER,optKey,n,REG_DWORD,&value,sizeof(value))==0;
}
static bool Wh_GetStringValue(PCWSTR n,wchar_t* p,size_t cap){
    DWORD bytes=DWORD(cap*sizeof(wchar_t));
    return RegGetValueW(HKEY_CURRENT_USER,optKey,n,RRF_RT_REG_SZ|RRF_ZEROONFAILURE,nullptr,p,&bytes)==0;
}
static bool Wh_SetStringValue(PCWSTR n,PCWSTR s){
    return RegSetKeyValueW(HKEY_CURRENT_USER,optKey,n,REG_SZ,s,DWORD((wcslen(s)+1)*2))==0;
}
static PCWSTR Wh_GetStringSetting(PCWSTR n,int idx=-1){
    wchar_t key[256]{},buf[8192]{};
    if(idx>=0){swprintf_s(key,L"Behavior.HiddenApps[%d]",idx);n=key;}
    DWORD size=sizeof(buf);
    RegGetValueW(HKEY_CURRENT_USER,cfgKey,n,RRF_RT_REG_SZ|RRF_ZEROONFAILURE,nullptr,buf,&size);
    return _wcsdup(buf);
}
static void Wh_FreeStringSetting(PCWSTR s){free((void*)s);}

