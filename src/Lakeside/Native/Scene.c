// One offscreen D3D11 device per renderer process. The simulator writes an
// ordered stream of shape instances; only the final 480x480 panel is read back.
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <node_api.h>
#include "Adapter.h"
#include "scene-shaders.h"

#define PIXELS (480u*480u)
#define SIZE (4*PIXELS)
#define MAX_SHAPES 8192u
#define MAX_POINTS 65536u
#define STRIDE (32u*sizeof(float))
#define TRY(call) do{if(FAILED(call))return FALSE;}while(0)

static ID3D11Device *dev;
static ID3D11DeviceContext *ctx;
static IDXGIDevice2 *queue;
static HANDLE fence;
static ID3D11VertexShader *vs;
static ID3D11PixelShader *ps;
static ID3D11ComputeShader *cs;
static ID3D11Buffer *instances,*points,*final,*readback,*lookup;
static ID3D11Texture2D *layers[4],*stage;
static ID3D11RenderTargetView *rtv;
static ID3D11ShaderResourceView *shapeView,*views[5],*rotation[2];
static ID3D11UnorderedAccessView *uav;
static ID3D11BlendState *blend;
static ID3D11RasterizerState *raster;
static const UINT heights[4]={160,330,105,480};
static BOOL initialized;

static void release(void *unused) {
    initialized=FALSE;
    if(ctx)ID3D11DeviceContext_ClearState(ctx);
    DROP(vs); DROP(ps); DROP(cs); DROP(shapeView);
    for(int i=0;i<5;i++)DROP(views[i]);
    for(int i=0;i<4;i++)DROP(layers[i]);
    DROP(rtv); DROP(rotation[0]); DROP(rotation[1]); DROP(uav);
    DROP(blend); DROP(raster); DROP(stage); DROP(instances); DROP(points);
    DROP(final); DROP(readback); DROP(lookup);
    DROP(queue); DROP(ctx); DROP(dev);
    if(fence){CloseHandle(fence);fence=NULL;}
}

static BOOL stream(ID3D11Buffer **buffer,ID3D11ShaderResourceView **srv,
                   DXGI_FORMAT format,UINT stride,UINT count,const void *data){
    D3D11_BUFFER_DESC desc={stride*count,data?D3D11_USAGE_IMMUTABLE:D3D11_USAGE_DYNAMIC,
        D3D11_BIND_SHADER_RESOURCE,data?0:D3D11_CPU_ACCESS_WRITE,0,0};
    D3D11_SUBRESOURCE_DATA init={data,0,0};
    TRY(ID3D11Device_CreateBuffer(dev,&desc,data?&init:NULL,buffer));
    D3D11_SHADER_RESOURCE_VIEW_DESC view={0};
    view.ViewDimension=D3D11_SRV_DIMENSION_BUFFER;
    view.Buffer.NumElements=count; view.Format=format;
    TRY(ID3D11Device_CreateShaderResourceView(dev,(ID3D11Resource*)*buffer,&view,srv));
    return TRUE;
}

static BOOL setup(LUID choice,const void *table){
    IDXGIAdapter1 *adapter=pick(choice);
    if(!adapter)return FALSE;
    D3D_FEATURE_LEVEL feature=D3D_FEATURE_LEVEL_11_0;
    HRESULT hr=D3D11CreateDevice((IDXGIAdapter*)adapter,D3D_DRIVER_TYPE_UNKNOWN,NULL,
        D3D11_CREATE_DEVICE_SINGLETHREADED,&feature,1,D3D11_SDK_VERSION,&dev,NULL,&ctx);
    DROP(adapter);
    if(FAILED(hr))return FALSE;
    TRY(ID3D11Device_QueryInterface(dev,&eventIID,(void**)&queue));
    fence=CreateEventW(NULL,FALSE,FALSE,NULL);
    if(!fence)return FALSE;
    TRY(ID3D11Device_CreateVertexShader(dev,vertex,sizeof(vertex),NULL,&vs));
    TRY(ID3D11Device_CreatePixelShader(dev,pixel,sizeof(pixel),NULL,&ps));
    TRY(ID3D11Device_CreateComputeShader(dev,rotate,sizeof(rotate),NULL,&cs));
    if(!stream(&instances,&shapeView,DXGI_FORMAT_R32G32B32A32_FLOAT,16,MAX_SHAPES*8,NULL) ||
       !stream(&points,&views[0],DXGI_FORMAT_R32G32_FLOAT,8,MAX_POINTS,NULL) ||
       !stream(&lookup,&rotation[1],DXGI_FORMAT_R32G32_UINT,8,PIXELS,table))return FALSE;

    D3D11_TEXTURE2D_DESC td={480,480,1,1,DXGI_FORMAT_R8G8B8A8_UNORM,{1,0},
        D3D11_USAGE_DYNAMIC,D3D11_BIND_SHADER_RESOURCE,D3D11_CPU_ACCESS_WRITE,0};
    for(UINT i=0;i<4;++i){
        td.Height=heights[i];
        TRY(ID3D11Device_CreateTexture2D(dev,&td,NULL,&layers[i]));
        TRY(ID3D11Device_CreateShaderResourceView(dev,(ID3D11Resource*)layers[i],NULL,&views[i+1]));
    }
    td.Height=480;td.Format=DXGI_FORMAT_R8G8B8A8_TYPELESS;
    td.Usage=D3D11_USAGE_DEFAULT;td.CPUAccessFlags=0;td.BindFlags|=D3D11_BIND_RENDER_TARGET;
    TRY(ID3D11Device_CreateTexture2D(dev,&td,NULL,&stage));
    D3D11_RENDER_TARGET_VIEW_DESC rtvDesc={0};
    rtvDesc.Format=DXGI_FORMAT_R8G8B8A8_UNORM; rtvDesc.ViewDimension=D3D11_RTV_DIMENSION_TEXTURE2D;
    TRY(ID3D11Device_CreateRenderTargetView(dev,(ID3D11Resource*)stage,&rtvDesc,&rtv));
    D3D11_SHADER_RESOURCE_VIEW_DESC srv={0};
    srv.Format=DXGI_FORMAT_R8G8B8A8_UINT;srv.ViewDimension=D3D11_SRV_DIMENSION_TEXTURE2D;
    srv.Texture2D.MipLevels=1;
    TRY(ID3D11Device_CreateShaderResourceView(dev,(ID3D11Resource*)stage,&srv,&rotation[0]));
    D3D11_BUFFER_DESC bd={SIZE,D3D11_USAGE_DEFAULT,D3D11_BIND_UNORDERED_ACCESS,0,0,0};
    TRY(ID3D11Device_CreateBuffer(dev,&bd,NULL,&final));
    bd.Usage=D3D11_USAGE_STAGING;bd.BindFlags=0;bd.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
    TRY(ID3D11Device_CreateBuffer(dev,&bd,NULL,&readback));
    D3D11_UNORDERED_ACCESS_VIEW_DESC ud={0};
    ud.ViewDimension=D3D11_UAV_DIMENSION_BUFFER;ud.Format=DXGI_FORMAT_R32_UINT;ud.Buffer.NumElements=PIXELS;
    TRY(ID3D11Device_CreateUnorderedAccessView(dev,(ID3D11Resource*)final,&ud,&uav));

    D3D11_BLEND_DESC bl={0};
    D3D11_RENDER_TARGET_BLEND_DESC *target=&bl.RenderTarget[0];
    target->BlendEnable=TRUE;target->SrcBlend=target->SrcBlendAlpha=D3D11_BLEND_ONE;
    target->DestBlend=target->DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;
    target->BlendOp=target->BlendOpAlpha=D3D11_BLEND_OP_ADD;
    target->RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
    TRY(ID3D11Device_CreateBlendState(dev,&bl,&blend));
    D3D11_RASTERIZER_DESC rd={0};
    rd.FillMode=D3D11_FILL_SOLID; rd.CullMode=D3D11_CULL_NONE;rd.DepthClipEnable=TRUE;
    TRY(ID3D11Device_CreateRasterizerState(dev,&rd,&raster));
    D3D11_VIEWPORT port={0,0,480,480,0,1};
    ID3D11DeviceContext_RSSetState(ctx,raster);
    ID3D11DeviceContext_RSSetViewports(ctx,1,&port);
    ID3D11DeviceContext_IASetPrimitiveTopology(ctx,D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
    ID3D11DeviceContext_OMSetBlendState(ctx,blend,NULL,0xffffffff);
    ID3D11DeviceContext_VSSetShader(ctx,vs,NULL,0);
    ID3D11DeviceContext_PSSetShader(ctx,ps,NULL,0);
    ID3D11DeviceContext_CSSetShader(ctx,cs,NULL,0);
    ID3D11DeviceContext_CSSetUnorderedAccessViews(ctx,0,1,&uav,NULL);
    ID3D11DeviceContext_VSSetShaderResources(ctx,0,1,&shapeView);
    ID3D11DeviceContext_PSSetShaderResources(ctx,1,5,views);
    return TRUE;
}

static BOOL upload(ID3D11Resource *resource,void *src,UINT bytes,UINT rows){
    D3D11_MAPPED_SUBRESOURCE m;
    TRY(ID3D11DeviceContext_Map(ctx,resource,0,D3D11_MAP_WRITE_DISCARD,0,&m));
    if(rows==1||m.RowPitch==bytes)memcpy(m.pData,src,bytes*rows);
    else for(UINT row=0;row<rows;row++)memcpy((BYTE*)m.pData+row*m.RowPitch,(BYTE*)src+row*bytes,bytes);
    ID3D11DeviceContext_Unmap(ctx,resource,0);
    return TRUE;
}

static BOOL render(void *cmd,UINT count,void *paths,UINT pairs,void **images,void *dst){
    if(!upload((ID3D11Resource*)instances,cmd,count*STRIDE,1)||
        (pairs&&!upload((ID3D11Resource*)points,paths,pairs*8,1)))return FALSE;
    for(int i=0;i<4;i++)if(images[i]&&!upload((ID3D11Resource*)layers[i],images[i],480*4,heights[i]))return FALSE;
    ID3D11DeviceContext_OMSetRenderTargets(ctx,1,&rtv,NULL);
    const FLOAT black[4]={0,0,0,1};
    ID3D11DeviceContext_ClearRenderTargetView(ctx,rtv,black);
    ID3D11DeviceContext_DrawInstanced(ctx,4,count,0,0);
    ID3D11DeviceContext_OMSetRenderTargets(ctx,0,NULL,NULL);
    ID3D11DeviceContext_CSSetShaderResources(ctx,0,2,rotation);
    ID3D11DeviceContext_Dispatch(ctx,PIXELS/128,1,1);
    ID3D11ShaderResourceView *empty=NULL;
    ID3D11DeviceContext_CSSetShaderResources(ctx,0,1,&empty);
    ID3D11DeviceContext_CopyResource(ctx,(ID3D11Resource*)readback,(ID3D11Resource*)final);
    TRY(IDXGIDevice2_EnqueueSetEvent(queue,fence));
    ID3D11DeviceContext_Flush(ctx);
    if(WaitForSingleObject(fence,500)!=WAIT_OBJECT_0)return FALSE;
    D3D11_MAPPED_SUBRESOURCE m;
    TRY(ID3D11DeviceContext_Map(ctx,(ID3D11Resource*)readback,0,D3D11_MAP_READ,0,&m));
    memcpy(dst,m.pData,SIZE);
    ID3D11DeviceContext_Unmap(ctx,(ID3D11Resource*)readback,0);
    initialized=TRUE;
    return TRUE;
}

static int data(napi_env env,napi_value arg,void **ptr,size_t bytes) {
    size_t n=0;
    return napi_get_buffer_info(env,arg,ptr,&n)==napi_ok && *ptr && n>=bytes;
}
static napi_value start(napi_env env,napi_callback_info info) {
    size_t n=2;napi_value args[2],result;LUID choice={0};void *table=NULL;
    release(NULL);
    if(napi_get_cb_info(env,info,&n,args,NULL,NULL)!=napi_ok||n!=2||
       !readChoice(env,args[0],&choice)||!data(env,args[1],&table,PIXELS*8)){
        napi_throw_error(env,NULL,"Invalid adapter or panel transform.");return NULL;
    }
    BOOL ok=setup(choice,table);
    if(!ok)release(NULL);
    napi_get_boolean(env,ok,&result);
    return result;
}
static napi_value frame(napi_env env,napi_callback_info info) {
    size_t n=9;napi_value args[9],result;void *cmd=NULL,*paths=NULL,*dst=NULL,*images[4]={0};
    uint32_t count,pairs;
    if(!dev||napi_get_cb_info(env,info,&n,args,NULL,NULL)!=napi_ok||n!=9||
       napi_get_value_uint32(env,args[1],&count)!=napi_ok||!count||count>MAX_SHAPES||
       napi_get_value_uint32(env,args[3],&pairs)!=napi_ok||pairs>MAX_POINTS||
       !data(env,args[0],&cmd,count*STRIDE)||!data(env,args[2],&paths,pairs*8)||!data(env,args[8],&dst,SIZE))goto invalid;
    for(int i=0;i<4;i++){
        napi_valuetype t;
        if(napi_typeof(env,args[i+4],&t)!=napi_ok)goto invalid;
        if(t==napi_null&&initialized)continue;
        if(!data(env,args[i+4],&images[i],480*4*heights[i]))goto invalid;
    }
    BOOL ok=render(cmd,count,paths,pairs,images,dst);
    if(!ok)release(NULL);
    napi_get_boolean(env,ok,&result);return result;
invalid:
    napi_throw_error(env,NULL,"Missing or invalid native scene buffer.");return NULL;
}
static napi_value stop(napi_env env,napi_callback_info info) {
    release(NULL);napi_value result;napi_get_undefined(env,&result);return result;
}
NAPI_MODULE_INIT(){
    napi_property_descriptor f[]={
        {"start",NULL,start,NULL,NULL,NULL,napi_default,NULL},
        {"frame",NULL,frame,NULL,NULL,NULL,napi_default,NULL},
        {"stop",NULL,stop,NULL,NULL,NULL,napi_default,NULL}};
    if(napi_define_properties(env,exports,3,f)!=napi_ok||
       napi_add_env_cleanup_hook(env,release,NULL)!=napi_ok)return NULL;
    return exports;
}
