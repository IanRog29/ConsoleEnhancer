// PrismaNrAmd.dll - "DLSS 5" (the DLSS-NR network) on AMD graphics cards for ConsoleEnhancer's own engine (D3D12), 2.2.1 (04-12-2026).
// It drives MochizukiNrRuntime.dll, the Mochi runtime (DLSSNR-AMD by mochizuki0323, MIT) as built by AMDNR (3zwr1), through the
// versioned C ABI of lmxxf's runtime (LmxxfNrGetApi, MIT): see MochiNrApi.h and licencias\amd\. No NVIDIA code or data ships: the
// model is made on the user's PC from the user's own nvngx_dlssnr.dll (engine\amd\dlssnr_extract_model.exe, mochizuki0323's model
// tools, MIT) and only read by the runtime.
// The engine records into one D3D12 command list; the runtime needs its producer work executed before EnqueueHip (it waits on the
// queue for it, runs the network on Vulkan or D3D12 and makes the queue wait for the result), so the engine submits what it has
// recorded before PNA_Run (EngineDlss5.cs, AmdFlush) and PNA_Run submits three things on the same queue, in order: the producer
// list (RecordInputs), EnqueueHip, and the consumer list (RecordOutputs + the copy of the runtime's output into the engine's).
// Every frame's job is retired once our fence passes it (the runtime frees its buffers on Retire).
// C API (P/Invoke from C#): PNA_Init, PNA_Run, PNA_ResetHistory, PNA_Status, PNA_LastError, PNA_Shutdown.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d12.h>
#include <d3dcompiler.h>
#include <deque>
#include <string>
#include <cstring>
#include <cstdio>
#include "MochiNrApi.h"

#pragma comment(lib, "d3d12.lib")

namespace {

constexpr UINT kRing = 8;

HMODULE g_mod = nullptr;
MochiNrApi g_api{};
PFN_MochizukiNrSetControls g_setControls = nullptr;
PFN_MochizukiNrGetControlDefaults g_getDefaults = nullptr;
void* g_ctx = nullptr;
ID3D12Device* g_dev = nullptr;
ID3D12CommandQueue* g_queue = nullptr;
ID3D12CommandAllocator* g_alloc[kRing]{};
ID3D12GraphicsCommandList* g_list[kRing]{};
UINT64 g_slotValue[kRing]{};
UINT64 g_value = 0, g_frame = 0, g_submits = 0;
ID3D12Fence* g_fence = nullptr;
HANDLE g_event = nullptr;
std::deque<std::pair<UINT64, void*>> g_retire;
MochizukiNrControls g_lastControls{};
bool g_haveControls = false;
char g_err[768] = "";

// The copy of the runtime's output into the engine's when the formats differ (a small compute shader, made the first time)
ID3D12RootSignature* g_rs = nullptr;
ID3D12PipelineState* g_pso = nullptr;
ID3D12DescriptorHeap* g_heap = nullptr;
UINT g_heapInc = 0;
bool g_copyBroken = false;

void Err(const char* fmt, ...) {
    va_list a; va_start(a, fmt); _vsnprintf_s(g_err, sizeof(g_err), _TRUNCATE, fmt, a); va_end(a);
}
void ErrRuntime(const char* what, int rc) {
    char e[512] = "";
    if (g_api.GetLastError) g_api.GetLastError(e, sizeof(e));
    Err("%s rc=%d%s%s", what, rc, e[0] ? ": " : "", e);
}

template <class T> void Rel(T*& p) { if (p) { p->Release(); p = nullptr; } }

void WaitValue(UINT64 v, DWORD ms) {
    if (!g_fence || g_fence->GetCompletedValue() >= v) return;
    if (SUCCEEDED(g_fence->SetEventOnCompletion(v, g_event))) WaitForSingleObject(g_event, ms);
}

void DrainRetire(bool all) {
    if (!g_fence || !g_ctx) return;
    if (all) WaitValue(g_value, 5000);
    UINT64 done = g_fence->GetCompletedValue();
    while (!g_retire.empty() && g_retire.front().first <= done) {
        if (g_api.Retire) g_api.Retire(g_ctx, g_retire.front().second);
        g_retire.pop_front();
    }
}

// An open list of the ring (its allocator free). nullptr = failed
ID3D12GraphicsCommandList* Open(UINT& slot) {
    slot = UINT(g_submits % kRing);
    if (g_slotValue[slot]) WaitValue(g_slotValue[slot], 4000);
    if (FAILED(g_alloc[slot]->Reset())) { Err("CommandAllocator::Reset"); return nullptr; }
    if (FAILED(g_list[slot]->Reset(g_alloc[slot], nullptr))) { Err("CommandList::Reset"); return nullptr; }
    return g_list[slot];
}

// Close (the runtime's Record* may have closed it already: E_INVALIDARG is "already closed") and execute
bool Submit(UINT slot, bool signal) {
    HRESULT hr = g_list[slot]->Close();
    if (FAILED(hr) && hr != E_INVALIDARG) { Err("CommandList::Close hr=0x%08lX", (unsigned long)hr); return false; }
    ID3D12CommandList* l[] = { g_list[slot] };
    g_queue->ExecuteCommandLists(1, l);
    ++g_submits;
    ++g_value;
    if (FAILED(g_queue->Signal(g_fence, g_value))) { Err("CommandQueue::Signal"); return false; }
    g_slotValue[slot] = g_value;
    (void)signal;
    return true;
}

void Transition(ID3D12GraphicsCommandList* l, ID3D12Resource* r, D3D12_RESOURCE_STATES a, D3D12_RESOURCE_STATES b) {
    if (a == b) return;   // (a transition to the same state is an invalid call)
    D3D12_RESOURCE_BARRIER x{};
    x.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    x.Transition.pResource = r;
    x.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    x.Transition.StateBefore = a;
    x.Transition.StateAfter = b;
    l->ResourceBarrier(1, &x);
}

const char kCopyHlsl[] =
    "Texture2D<float4> I : register(t0);\n"
    "RWTexture2D<float4> O : register(u0);\n"
    "cbuffer C : register(b0) { uint W, H; }\n"
    "[numthreads(8, 8, 1)] void main(uint3 id : SV_DispatchThreadID) { if (id.x < W && id.y < H) O[id.xy] = float4(I[id.xy].rgb, 1); }\n";

bool MakeCopy() {
    if (g_pso) return true;
    if (g_copyBroken) return false;
    g_copyBroken = true;
    HMODULE dc = LoadLibraryExW(L"d3dcompiler_47.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!dc) { Err("d3dcompiler_47.dll"); return false; }
    auto comp = reinterpret_cast<pD3DCompile>(GetProcAddress(dc, "D3DCompile"));
    if (!comp) { Err("D3DCompile"); return false; }
    ID3DBlob* cs = nullptr; ID3DBlob* er = nullptr;
    if (FAILED(comp(kCopyHlsl, sizeof(kCopyHlsl) - 1, "nrcopy", nullptr, nullptr, "main", "cs_5_1", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &cs, &er))) {
        Err("copy shader: %s", er ? (const char*)er->GetBufferPointer() : "?"); Rel(er); return false;
    }
    D3D12_DESCRIPTOR_RANGE rg[2]{};
    rg[0].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV; rg[0].NumDescriptors = 1; rg[0].OffsetInDescriptorsFromTableStart = 0;
    rg[1].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_UAV; rg[1].NumDescriptors = 1; rg[1].OffsetInDescriptorsFromTableStart = 1;
    D3D12_ROOT_PARAMETER rp[2]{};
    rp[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS; rp[0].Constants.Num32BitValues = 2;
    rp[0].ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;
    rp[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE; rp[1].DescriptorTable.NumDescriptorRanges = 2;
    rp[1].DescriptorTable.pDescriptorRanges = rg; rp[1].ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL;
    D3D12_ROOT_SIGNATURE_DESC rsd{}; rsd.NumParameters = 2; rsd.pParameters = rp;
    ID3DBlob* sig = nullptr;
    if (FAILED(D3D12SerializeRootSignature(&rsd, D3D_ROOT_SIGNATURE_VERSION_1, &sig, &er))) { Err("root signature"); Rel(cs); Rel(er); return false; }
    HRESULT hr = g_dev->CreateRootSignature(0, sig->GetBufferPointer(), sig->GetBufferSize(), IID_PPV_ARGS(&g_rs));
    Rel(sig);
    if (FAILED(hr)) { Err("CreateRootSignature"); Rel(cs); return false; }
    D3D12_COMPUTE_PIPELINE_STATE_DESC pd{}; pd.pRootSignature = g_rs; pd.CS.pShaderBytecode = cs->GetBufferPointer(); pd.CS.BytecodeLength = cs->GetBufferSize();
    hr = g_dev->CreateComputePipelineState(&pd, IID_PPV_ARGS(&g_pso));
    Rel(cs);
    if (FAILED(hr)) { Err("CreateComputePipelineState"); return false; }
    D3D12_DESCRIPTOR_HEAP_DESC hd{}; hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV; hd.NumDescriptors = 2 * kRing; hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    if (FAILED(g_dev->CreateDescriptorHeap(&hd, IID_PPV_ARGS(&g_heap)))) { Err("CreateDescriptorHeap"); Rel(g_pso); return false; }
    g_heapInc = g_dev->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
    g_copyBroken = false;
    return true;
}

void Release() {
    if (g_ctx) {
        DrainRetire(true);
        if (g_api.Drain) g_api.Drain(g_ctx);
        DrainRetire(true);
        if (g_api.Destroy) g_api.Destroy(g_ctx);
        g_ctx = nullptr;
    }
    g_retire.clear();
    for (UINT i = 0; i < kRing; i++) { Rel(g_list[i]); Rel(g_alloc[i]); g_slotValue[i] = 0; }
    Rel(g_fence);
    if (g_event) { CloseHandle(g_event); g_event = nullptr; }
    Rel(g_heap); Rel(g_pso); Rel(g_rs);
    g_copyBroken = false;
    Rel(g_queue); Rel(g_dev);
    g_haveControls = false;
}

} // namespace

extern "C" {

__declspec(dllexport) const char* __stdcall PNA_LastError() { return g_err; }

// root: the folder with MochizukiNrRuntime.dll and dlssnr-amd\ (shaders and the model made on this PC). flags: 1 = run RDNA 3 on the
// runtime's RDNA 2 path (AMDNR_MOCHI_FORCE_RDNA2=1: RDNA 3 needs ACO records that ConsoleEnhancer does not ship). 1 = bien
__declspec(dllexport) int __stdcall PNA_Init(ID3D12Device* device, ID3D12CommandQueue* queue, const wchar_t* root, int flags) {
    if (g_ctx) return 1;
    if (!device || !queue || !root) { Err("PNA_Init: argumentos"); return 0; }
    if (flags & 1) SetEnvironmentVariableW(L"AMDNR_MOCHI_FORCE_RDNA2", L"1");
    if (!g_mod) {
        std::wstring dll = std::wstring(root) + L"\\MochizukiNrRuntime.dll";
        g_mod = LoadLibraryExW(dll.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
        if (!g_mod) { Err("LoadLibraryExW(MochizukiNrRuntime.dll) Win32=%lu", GetLastError()); return 0; }
        auto get = reinterpret_cast<PFN_MochiNrGetApi>(GetProcAddress(g_mod, "MochizukiNrGetApi"));
        if (!get) get = reinterpret_cast<PFN_MochiNrGetApi>(GetProcAddress(g_mod, "LmxxfNrGetApi"));
        if (!get) { Err("MochizukiNrRuntime.dll sin MochizukiNrGetApi / LmxxfNrGetApi"); return 0; }
        MochiNrApi api{}; api.struct_size = sizeof(api);
        int rc = get(MOCHI_NR_ABI_VERSION, &api);
        if (rc != MOCHI_NR_OK || !api.Create || !api.PrepareFrame || !api.RecordInputs || !api.EnqueueHip || !api.RecordOutputs || !api.Retire) {
            Err("GetApi rc=%d (ABI %u)", rc, MOCHI_NR_ABI_VERSION); return 0;
        }
        g_api = api;
        g_setControls = reinterpret_cast<PFN_MochizukiNrSetControls>(GetProcAddress(g_mod, "MochizukiNrSetControls"));
        g_getDefaults = reinterpret_cast<PFN_MochizukiNrGetControlDefaults>(GetProcAddress(g_mod, "MochizukiNrGetControlDefaults"));
    }
    g_dev = device; g_dev->AddRef();
    g_queue = queue; g_queue->AddRef();
    for (UINT i = 0; i < kRing; i++) {
        if (FAILED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&g_alloc[i]))) ||
            FAILED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, g_alloc[i], nullptr, IID_PPV_ARGS(&g_list[i])))) {
            Err("CreateCommandList"); Release(); return 0;
        }
        g_list[i]->Close();
    }
    if (FAILED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_fence)))) { Err("CreateFence"); Release(); return 0; }
    g_event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (g_api.QueryCapabilities) { MochiNrCapabilities c{}; c.struct_size = sizeof(c); g_api.QueryCapabilities(&c); }
    MochiNrCreateInfo ci{};
    ci.struct_size = sizeof(ci); ci.device = device; ci.queue = queue; ci.assets_directory = root;
    ci.flags = MOCHI_NR_CREATE_FLAG_ZERO_OUTPUT_FALLBACK;
    int rc = g_api.Create(&ci, &g_ctx);
    if (rc != MOCHI_NR_OK || !g_ctx) { ErrRuntime("Create", rc); g_ctx = nullptr; Release(); return 0; }
    if (g_api.PrepareSession) {
        rc = g_api.PrepareSession(g_ctx);
        if (rc != MOCHI_NR_OK && rc != MOCHI_NR_UNAVAILABLE) { ErrRuntime("PrepareSession", rc); Release(); return 0; }
    }
    g_err[0] = 0;
    return 1;
}

// What the runtime is doing (building the network, the architecture...), for the log
__declspec(dllexport) int __stdcall PNA_Status(char* buf, int chars) {
    if (!buf || chars <= 0) return 0;
    buf[0] = 0;
    if (g_ctx && g_api.GetStatus) g_api.GetStatus(g_ctx, buf, (uint32_t)chars);
    return 1;
}

__declspec(dllexport) void __stdcall PNA_ResetHistory() { if (g_ctx && g_api.ResetHistory) g_api.ResetHistory(g_ctx); }

// The network over color (w x h, NON_PIXEL_SHADER_RESOURCE; it stays so) into output (w x h, UNORDERED_ACCESS; it stays so), with
// the passes inside the runtime (1-3; passK = the strength of each, 3 floats). mvec (RG16F, pixels, current -> previous) and depth
// (R32F, 1 = near) of w x h, NON_PIXEL_SHADER_RESOURCE. Whatever the engine recorded before must already be on the queue.
// 1 = output written; 2 = the runtime is not ready yet (building the network): output untouched; 0 = error (PNA_LastError)
__declspec(dllexport) int __stdcall PNA_Run(ID3D12Resource* color, ID3D12Resource* output, ID3D12Resource* mvec, ID3D12Resource* depth,
    unsigned w, unsigned h, float mvScaleX, float mvScaleY, int style, float intensity, float tone, float structure, float skin,
    int autoMask, int passes, const float* passK, int reset, int renodx) {
    if (!g_ctx) { Err("PNA_Run sin PNA_Init"); return 0; }
    if (!color || !output || w == 0 || h == 0) { Err("PNA_Run: argumentos"); return 0; }
    DrainRetire(false);
    while (g_retire.size() > 3) { WaitValue(g_retire.front().first, 200); DrainRetire(false); if (g_retire.size() > 3) break; }
    if (passes < 1) passes = 1; if (passes > 3) passes = 3;
    float k[3] = { 1.f, 1.f, 1.f };
    if (passK) for (int i = 0; i < 3; i++) k[i] = passK[i];
    // The model's controls (NVIDIA's names), only when they change
    if (g_setControls) {
        MochizukiNrControls c{};
        c.struct_size = sizeof(c);
        if (g_getDefaults) g_getDefaults(&c);
        c.struct_size = sizeof(c);
        c.intensity = intensity * k[0]; c.style = (uint32_t)(style < 0 ? 0 : style > 2 ? 2 : style);
        c.local_tone = tone * k[0]; c.local_structure = structure * k[0]; c.skin_structure = skin * k[0];
        c.automatic_mask = autoMask ? 1u : 0u;
        for (int i = 0; i < 2; i++) {
            float kk = k[i + 1];
            c.pass[i].used = 1; c.pass[i].style = c.style;
            c.pass[i].intensity = intensity * kk; c.pass[i].local_tone = tone * kk; c.pass[i].local_structure = structure * kk;
            c.pass[i].skin_structure = skin * kk; c.pass[i].automatic_mask = c.automatic_mask;
        }
        c.renodx = renodx ? 1u : 0u;
        if (!g_haveControls || memcmp(&c, &g_lastControls, sizeof(c)) != 0) {
            g_setControls(g_ctx, &c);
            g_lastControls = c; g_haveControls = true;
        }
    }
    UINT ps;
    ID3D12GraphicsCommandList* pl = Open(ps);
    if (!pl) return 0;
    MochiNrFrameInfo fi{};
    fi.struct_size = sizeof(fi);
    fi.frame_id = ++g_frame;
    fi.command_list = pl;
    fi.color_width = w; fi.color_height = h;
    fi.color = color; fi.color_state = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
    fi.flags = MOCHI_NR_FRAME_FLAG_STRENGTH | MOCHI_NR_FRAME_FLAG_STYLE | (mvec ? MOCHI_NR_FRAME_FLAG_TEMPORAL : 0u);
    fi.transfer_strength = 1.f; fi.color_strength = 1.f; fi.model_scale = 1.f;
    fi.passes = (uint32_t)passes;
    fi.motion = mvec; fi.motion_state = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE; fi.motion_width = w; fi.motion_height = h;
    fi.motion_scale_x = mvScaleX; fi.motion_scale_y = mvScaleY;
    fi.reset = reset ? 1u : 0u;
    fi.style = (uint32_t)(style < 0 ? 0 : style > 2 ? 2 : style);
    fi.depth = depth; fi.depth_state = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE; fi.depth_inverted = 1;
    MochiNrJob job{}; job.struct_size = sizeof(job);
    int rc = g_api.PrepareFrame(g_ctx, &fi, &job);
    if (rc != MOCHI_NR_OK) {
        pl->Close();
        if (rc == MOCHI_NR_UNAVAILABLE) { g_err[0] = 0; return 2; }
        ErrRuntime("PrepareFrame", rc);
        return 0;
    }
    ID3D12Resource* priv = static_cast<ID3D12Resource*>(job.private_output);
    if (!priv) { pl->Close(); if (g_api.CancelUnsubmitted) g_api.CancelUnsubmitted(g_ctx, job.handle); Err("PrepareFrame sin salida"); return 0; }
    D3D12_RESOURCE_DESC pdsc = priv->GetDesc(), odsc = output->GetDesc();
    if (pdsc.Width != odsc.Width || pdsc.Height != odsc.Height) {
        pl->Close(); if (g_api.CancelUnsubmitted) g_api.CancelUnsubmitted(g_ctx, job.handle);
        Err("salida del runtime %llux%u, la del motor %llux%u", (unsigned long long)pdsc.Width, pdsc.Height, (unsigned long long)odsc.Width, odsc.Height);
        return 0;
    }
    // (1) producer: the runtime reads the frame
    rc = g_api.RecordInputs(g_ctx, job.handle, pl);
    if (rc != MOCHI_NR_OK) { pl->Close(); if (g_api.CancelUnsubmitted) g_api.CancelUnsubmitted(g_ctx, job.handle); ErrRuntime("RecordInputs", rc); return 0; }
    if (!Submit(ps, false)) { if (g_api.CancelUnsubmitted) g_api.CancelUnsubmitted(g_ctx, job.handle); return 0; }
    // (2) the network
    rc = g_api.EnqueueHip(g_ctx, job.handle, g_queue);
    if (rc != MOCHI_NR_OK) { ErrRuntime("EnqueueHip", rc); if (g_api.CancelUnsubmitted) g_api.CancelUnsubmitted(g_ctx, job.handle); return 0; }
    // (3) consumer: the runtime's output, then into the engine's
    UINT cs;
    ID3D12GraphicsCommandList* cl = Open(cs);
    if (!cl) { g_retire.emplace_back(g_value, job.handle); return 0; }
    rc = g_api.RecordOutputs(g_ctx, job.handle, cl);
    if (rc != MOCHI_NR_OK) { ErrRuntime("RecordOutputs", rc); Submit(cs, false); g_retire.emplace_back(g_value, job.handle); return 0; }
    // RecordOutputs may close the list it is handed (as the add-ons that use this runtime do): it goes on its own, the copy in the next
    if (!Submit(cs, false)) { g_retire.emplace_back(g_value, job.handle); return 0; }
    UINT xs;
    ID3D12GraphicsCommandList* xl = Open(xs);
    if (!xl) { g_retire.emplace_back(g_value, job.handle); return 0; }
    bool same = pdsc.Format == odsc.Format;
    if (same) {
        Transition(xl, priv, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_SOURCE);
        Transition(xl, output, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_DEST);
        xl->CopyResource(output, priv);
        Transition(xl, output, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        Transition(xl, priv, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
    } else if (MakeCopy()) {
        D3D12_CPU_DESCRIPTOR_HANDLE c0 = g_heap->GetCPUDescriptorHandleForHeapStart();
        c0.ptr += (SIZE_T)(2 * xs) * g_heapInc;
        D3D12_CPU_DESCRIPTOR_HANDLE c1 = c0; c1.ptr += g_heapInc;
        D3D12_SHADER_RESOURCE_VIEW_DESC sv{};
        sv.Format = pdsc.Format; sv.ViewDimension = D3D12_SRV_DIMENSION_TEXTURE2D; sv.Shader4ComponentMapping = D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING;
        sv.Texture2D.MipLevels = 1;
        g_dev->CreateShaderResourceView(priv, &sv, c0);
        D3D12_UNORDERED_ACCESS_VIEW_DESC uv{}; uv.Format = odsc.Format; uv.ViewDimension = D3D12_UAV_DIMENSION_TEXTURE2D;
        g_dev->CreateUnorderedAccessView(output, nullptr, &uv, c1);
        D3D12_GPU_DESCRIPTOR_HANDLE g0 = g_heap->GetGPUDescriptorHandleForHeapStart();
        g0.ptr += (UINT64)(2 * xs) * g_heapInc;
        xl->SetDescriptorHeaps(1, &g_heap);
        xl->SetComputeRootSignature(g_rs);
        xl->SetPipelineState(g_pso);
        UINT wh[2] = { w, h };
        xl->SetComputeRoot32BitConstants(0, 2, wh, 0);
        xl->SetComputeRootDescriptorTable(1, g0);
        xl->Dispatch((w + 7) / 8, (h + 7) / 8, 1);
        D3D12_RESOURCE_BARRIER u{}; u.Type = D3D12_RESOURCE_BARRIER_TYPE_UAV; u.UAV.pResource = output;
        xl->ResourceBarrier(1, &u);
    } else {
        Submit(xs, false);
        g_retire.emplace_back(g_value, job.handle);
        return 0;   // (Err de MakeCopy)
    }
    if (!Submit(xs, true)) { g_retire.emplace_back(g_value, job.handle); return 0; }
    g_retire.emplace_back(g_value, job.handle);
    return 1;
}

__declspec(dllexport) void __stdcall PNA_Shutdown() {
    Release();
    // (the runtime DLL stays loaded until the process ends: unloading it with work in flight is worse)
}

} // extern "C"
