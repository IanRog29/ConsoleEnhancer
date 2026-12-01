// CeProf.dll - 27-11-2026 (1.3.13). Profundidad con IA para Enhanced RT "Con IA (experimental)": Depth Anything V2 Small (ONNX, Apache-2.0)
// con ONNX Runtime (MIT) sobre DirectML. API en C para el motor (P/Invoke desde src\Motor\Engine\EngineProf.cs):
//   PROF_Init(modelo, luid de la grafica del motor, ancho, alto)   PROF_Run(entrada NCHW float normalizada, salida ancho*alto)   PROF_Close
// Compilar: scripts\build_prof.ps1
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <dxgi1_4.h>
#include <stdio.h>
#include <string.h>
#include <string>
#include "onnxruntime_c_api.h"
#include "dml_provider_factory.h"
#pragma comment(lib, "dxgi.lib")

namespace {
const OrtApi* A = nullptr;
OrtEnv* env = nullptr;
OrtSession* ses = nullptr;
OrtMemoryInfo* mem = nullptr;
int W = 0, H = 0;
std::string entrada, salida;
char error[512] = "";

bool Mal(OrtStatus* s, const char* donde)
{
    if (!s) return false;
    _snprintf_s(error, sizeof error, _TRUNCATE, "%s: %s", donde, A->GetErrorMessage(s));
    A->ReleaseStatus(s);
    return true;
}
// el indice DXGI (el que usa DirectML) de la grafica con ese LUID; 0 si no se encuentra
int Indice(long long luid)
{
    IDXGIFactory1* f = nullptr; int r = 0;
    if (FAILED(CreateDXGIFactory1(__uuidof(IDXGIFactory1), (void**)&f))) return 0;
    IDXGIAdapter1* a = nullptr;
    for (UINT i = 0; f->EnumAdapters1(i, &a) == S_OK; i++)
    {
        DXGI_ADAPTER_DESC1 d; a->GetDesc1(&d); a->Release();
        long long l = ((long long)d.AdapterLuid.HighPart << 32) | d.AdapterLuid.LowPart;
        if (l == luid) { r = (int)i; break; }
    }
    f->Release();
    return r;
}
}

extern "C" {
__declspec(dllexport) const char* __stdcall PROF_LastError() { return error; }

__declspec(dllexport) void __stdcall PROF_Close()
{
    if (A) { if (ses) A->ReleaseSession(ses); if (mem) A->ReleaseMemoryInfo(mem); if (env) A->ReleaseEnv(env); }
    ses = nullptr; mem = nullptr; env = nullptr;
}

__declspec(dllexport) int __stdcall PROF_Init(const wchar_t* modelo, long long luid, int ancho, int alto)
{
    PROF_Close(); error[0] = 0;
    A = OrtGetApiBase()->GetApi(ORT_API_VERSION);
    if (!A) { strcpy_s(error, "onnxruntime.dll de otra version"); return 0; }
    W = ancho; H = alto;
    OrtSessionOptions* o = nullptr;
    if (Mal(A->CreateEnv(ORT_LOGGING_LEVEL_ERROR, "ce", &env), "CreateEnv")) return 0;
    if (Mal(A->CreateSessionOptions(&o), "CreateSessionOptions")) return 0;
    A->DisableMemPattern(o); A->SetSessionExecutionMode(o, ORT_SEQUENTIAL); A->SetSessionGraphOptimizationLevel(o, ORT_ENABLE_ALL);
    A->SetIntraOpNumThreads(o, 1);
    // las dimensiones fijas: con ellas libres DirectML tarda 15 veces mas
    A->AddFreeDimensionOverrideByName(o, "batch_size", 1); A->AddFreeDimensionOverrideByName(o, "height", H); A->AddFreeDimensionOverrideByName(o, "width", W);
    bool bien = !Mal(OrtSessionOptionsAppendExecutionProvider_DML(o, Indice(luid)), "DirectML") && !Mal(A->CreateSession(env, modelo, o, &ses), "CreateSession");
    A->ReleaseSessionOptions(o);
    if (!bien) return 0;
    OrtAllocator* al = nullptr; char* n = nullptr;
    if (Mal(A->GetAllocatorWithDefaultOptions(&al), "Allocator")) return 0;
    if (Mal(A->SessionGetInputName(ses, 0, al, &n), "InputName")) return 0;
    entrada = n; al->Free(al, n);
    if (Mal(A->SessionGetOutputName(ses, 0, al, &n), "OutputName")) return 0;
    salida = n; al->Free(al, n);
    return Mal(A->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &mem), "MemoryInfo") ? 0 : 1;
}

__declspec(dllexport) int __stdcall PROF_Run(float* nchw, float* profundidad)
{
    if (!ses) { strcpy_s(error, "sin sesion"); return 0; }
    int64_t forma[4] = { 1, 3, H, W };
    OrtValue* x = nullptr; OrtValue* y = nullptr;
    if (Mal(A->CreateTensorWithDataAsOrtValue(mem, nchw, (size_t)3 * W * H * sizeof(float), forma, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &x), "Tensor")) return 0;
    const char* ni[1] = { entrada.c_str() }; const char* no[1] = { salida.c_str() };
    bool bien = !Mal(A->Run(ses, nullptr, ni, (const OrtValue* const*)&x, 1, no, 1, &y), "Run");
    if (bien)
    {
        float* d = nullptr;
        bien = !Mal(A->GetTensorMutableData(y, (void**)&d), "Datos");
        if (bien) memcpy(profundidad, d, (size_t)W * H * sizeof(float));
    }
    if (x) A->ReleaseValue(x);
    if (y) A->ReleaseValue(y);
    return bien ? 1 : 0;
}
}
