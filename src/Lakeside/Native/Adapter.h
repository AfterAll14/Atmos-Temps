static const GUID factoryIID={0x770aae78,0xf26f,0x4dba,{0xa8,0x29,0x25,0x3c,0x83,0xd1,0xb3,0x87}};
static const GUID eventIID={0x05008617,0xfbfd,0x4051,{0xa7,0x90,0x14,0x48,0x84,0xb4,0xf6,0xa9}};
#define DROP(p) do {if(p){IUnknown_Release((IUnknown*)(p)); (p)=NULL;}}while(0)
// Match the exact DXGI LUID even if the tray and renderer enumerate in different orders.
static BOOL readChoice(napi_env env,napi_value value,LUID *choice){
    napi_valuetype type;
    if(napi_typeof(env,value,&type)!=napi_ok)return FALSE;
    napi_value low,high;
    uint32_t lo,hi;
    if(type!=napi_object ||
       napi_get_named_property(env,value,"low",&low)!=napi_ok ||
       napi_get_named_property(env,value,"high",&high)!=napi_ok ||
       napi_get_value_uint32(env,low,&lo)!=napi_ok ||
       napi_get_value_uint32(env,high,&hi)!=napi_ok)return FALSE;
    choice->LowPart=lo;
    choice->HighPart=(LONG)hi;
    return TRUE;
}
static IDXGIAdapter1 *pick(LUID choice){
    IDXGIFactory1 *factory=NULL;
    if(FAILED(CreateDXGIFactory1(&factoryIID,(void**)&factory)))return NULL;
    IDXGIAdapter1 *selected=NULL;
    for(UINT i=0;i<252;i++){
        IDXGIAdapter1 *adapter=NULL;
        if(FAILED(IDXGIFactory1_EnumAdapters1(factory,i,&adapter)))break;
        DXGI_ADAPTER_DESC1 desc;
        if(SUCCEEDED(IDXGIAdapter1_GetDesc1(adapter,&desc)) &&
           !(desc.Flags & (DXGI_ADAPTER_FLAG_SOFTWARE|DXGI_ADAPTER_FLAG_REMOTE))){
            if(desc.AdapterLuid.LowPart==choice.LowPart && desc.AdapterLuid.HighPart==choice.HighPart){
                selected=adapter;
                break;
            }
        }
        DROP(adapter);
    }
    DROP(factory);return selected;
}
