// PuenteAv.cpp - (06-12-2026, 2.2.43, RPINTEGRADO) La imagen y el sonido de la PS5 por Remote Play, dentro de CePuentePs5.exe.
// El usuario: "veyra no incluye el remote integrado en su app?" -> "dale": Remote Play de la PS5 sin la app de Sony ni chiaki-ng.
// CePuentePs5 ejecutar --video 1: la sesion de libchiaki pide video (1080p / 60, H.264) y sonido. Aqui:
//  - VIDEO: el H.264 de la PS5 (Annex B, una imagen por llamada) al decodificador de Windows (Media Foundation, msmpeg2vdec, modo de baja
//    latencia) -> NV12 -> memoria compartida "Local\CePuentePs5Video" (3 ranuras; el motor coge la ultima: src\Motor\Engine\PuenteSource.cs)
//    y el evento "Local\CePuentePs5VideoEv". Formato de la memoria: VidHdr abajo (el motor lo lee igual).
//  - SONIDO: Opus de la PS5 -> libopus (obj\opus, BSD) -> WASAPI compartido en la salida de sonido de Windows, con la cola corta (si pasa
//    de 80 ms se tira lo que llega: mejor un corte que retraso). Volumen con la orden "volumen N" (0-100).
// Codigo propio (no de Veyra). Va en el mismo exe que libchiaki (AGPL-3.0-only, ver CePuentePs5.cpp).
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mftransform.h>
#include <mferror.h>
#include <wmcodecdsp.h>
#include <codecapi.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <stdint.h>
#include <string>
#include <mutex>
#include <opus.h>

#pragma comment(lib, "mfplat.lib")
#pragma comment(lib, "mfuuid.lib")
#pragma comment(lib, "wmcodecdspuuid.lib")
#pragma comment(lib, "ole32.lib")

void AvLog(const char* nivel, const std::string& msg);   // (CePuentePs5.cpp: a chiaki.log)

// ------------------------------------------------------------------------------------------------ memoria compartida
#pragma pack(push, 8)
struct VidSlot { volatile LONG64 seq; LONG64 qpc; uint32_t w, h, pitch, fmt; };
struct VidHdr
{
    uint32_t magic, version, nslots, slotBytes;
    volatile LONG latest, reading, writerPid, frames;
    VidSlot slot[3];
};
#pragma pack(pop)
static const uint32_t kMagic = 0x31564543;   // "CEV1"
static const uint32_t kDataOff = 4096;
static const uint32_t kSlotBytes = 3840u * 2160u * 3u / 2u;   // (hasta 4K NV12)
static HANDLE g_map, g_ev;
static VidHdr* g_hdr;
static uint8_t* g_base;
static LONG64 g_seq;

// ------------------------------------------------------------------------------------------------ decodificador
static IMFTransform* g_mft;
static IMFSample* g_out;      // (la muestra de salida, si el decodificador no las da)
static DWORD g_outSize;
static UINT32 g_w, g_h, g_hAl; static LONG g_stride;
static LONGLONG g_t;
static std::mutex g_vmx;
static int g_errores;

template <class T> static void Rel(T*& p) { if (p) { p->Release(); p = nullptr; } }

static bool PonSalida()
{
    for (DWORD i = 0;; i++)
    {
        IMFMediaType* t = nullptr;
        if (FAILED(g_mft->GetOutputAvailableType(0, i, &t))) return false;
        GUID sub; t->GetGUID(MF_MT_SUBTYPE, &sub);
        if (sub == MFVideoFormat_NV12)
        {
            HRESULT hr = g_mft->SetOutputType(0, t, 0);
            Rel(t);
            if (FAILED(hr)) return false;
            IMFMediaType* c = nullptr;
            if (SUCCEEDED(g_mft->GetOutputCurrentType(0, &c)))
            {
                MFGetAttributeSize(c, MF_MT_FRAME_SIZE, &g_w, &g_hAl);
                g_h = g_hAl;
                MFVideoArea a; UINT32 n = 0;
                if (SUCCEEDED(c->GetBlob(MF_MT_MINIMUM_DISPLAY_APERTURE, (UINT8*)&a, sizeof a, &n)) && a.Area.cy > 0) { g_h = (UINT32)a.Area.cy; if (a.Area.cx > 0) g_w = (UINT32)a.Area.cx; }
                UINT32 st = 0; g_stride = SUCCEEDED(c->GetUINT32(MF_MT_DEFAULT_STRIDE, &st)) ? (LONG)st : 0;
                Rel(c);
            }
            MFT_OUTPUT_STREAM_INFO si = {}; g_mft->GetOutputStreamInfo(0, &si); g_outSize = si.cbSize;
            Rel(g_out);
            char b[160]; _snprintf_s(b, sizeof b, _TRUNCATE, "Video: decodificador listo, %ux%u (alto alineado %u, paso %ld)", g_w, g_h, g_hAl, g_stride);
            AvLog("I", b);
            return true;
        }
        Rel(t);
    }
}

static bool CreaDecoder()
{
    Rel(g_out); Rel(g_mft); g_w = g_h = g_hAl = 0;
    HRESULT hr = CoCreateInstance(CLSID_CMSH264DecoderMFT, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&g_mft));
    if (FAILED(hr)) { AvLog("E", "Video: no hay decodificador H.264 de Windows (Media Foundation)"); return false; }
    IMFAttributes* at = nullptr;
    if (SUCCEEDED(g_mft->GetAttributes(&at))) { at->SetUINT32(CODECAPI_AVLowLatencyMode, TRUE); Rel(at); }
    IMFMediaType* in = nullptr; MFCreateMediaType(&in);
    in->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    in->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
    in->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    hr = g_mft->SetInputType(0, in, 0); Rel(in);
    if (FAILED(hr)) { AvLog("E", "Video: el decodificador no acepta H.264"); Rel(g_mft); return false; }
    PonSalida();   // (puede fallar hasta la primera imagen: entonces llega STREAM_CHANGE)
    g_mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
    g_mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
    g_t = 0;
    return true;
}

static void Publica(const uint8_t* y, const uint8_t* uv, LONG pitch)
{
    if (!g_hdr || g_w == 0 || g_h == 0 || (uint64_t)g_w * g_h * 3 / 2 > kSlotBytes) return;
    LONG lat = g_hdr->latest, rd = g_hdr->reading, k = 0;
    for (; k < 3; k++) if (k != lat && k != rd) break;
    if (k >= 3) k = (lat + 1) % 3;
    uint8_t* d = g_base + kDataOff + (size_t)k * kSlotBytes;
    for (UINT32 r = 0; r < g_h; r++) memcpy(d + (size_t)r * g_w, y + (size_t)r * pitch, g_w);
    uint8_t* du = d + (size_t)g_w * g_h;
    for (UINT32 r = 0; r < g_h / 2; r++) memcpy(du + (size_t)r * g_w, uv + (size_t)r * pitch, g_w);
    VidSlot& s = g_hdr->slot[k];
    LARGE_INTEGER q; QueryPerformanceCounter(&q);
    s.w = g_w; s.h = g_h; s.pitch = g_w; s.fmt = 3; s.qpc = q.QuadPart;
    MemoryBarrier();
    s.seq = ++g_seq;
    MemoryBarrier();
    InterlockedExchange(&g_hdr->latest, k);
    InterlockedIncrement(&g_hdr->frames);
    SetEvent(g_ev);
}

static void Saca()
{
    for (;;)
    {
        MFT_OUTPUT_STREAM_INFO si = {}; g_mft->GetOutputStreamInfo(0, &si);
        bool propias = (si.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES)) != 0;
        if (!propias) Rel(g_out);   // (una muestra nueva por imagen: reutilizarla da E_FAIL en el decodificador de Windows)
        if (!propias && !g_out && si.cbSize > 0)
        {
            IMFMediaBuffer* b = nullptr;
            if (FAILED(MFCreateMemoryBuffer(si.cbSize, &b))) return;
            MFCreateSample(&g_out); g_out->AddBuffer(b); Rel(b); g_outSize = si.cbSize;
        }
        MFT_OUTPUT_DATA_BUFFER ob = {}; ob.pSample = propias ? nullptr : g_out;
        DWORD st = 0;
        HRESULT hr = g_mft->ProcessOutput(0, 1, &ob, &st);
        if (ob.pEvents) ob.pEvents->Release();
        if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT) return;
        if (hr == MF_E_TRANSFORM_STREAM_CHANGE) { if (!PonSalida()) return; continue; }
        if (FAILED(hr)) { if (++g_errores < 5) { char e[80]; _snprintf_s(e, sizeof e, _TRUNCATE, "Video: ProcessOutput 0x%08lX", (unsigned long)hr); AvLog("E", e); } return; }
        IMFMediaBuffer* buf = nullptr;
        if (ob.pSample && SUCCEEDED(ob.pSample->ConvertToContiguousBuffer(&buf)))
        {
            IMF2DBuffer* b2 = nullptr; BYTE* p = nullptr; LONG pitch = 0;
            if (SUCCEEDED(buf->QueryInterface(IID_PPV_ARGS(&b2))) && SUCCEEDED(b2->Lock2D(&p, &pitch)))
            {
                Publica(p, p + (size_t)pitch * g_hAl, pitch);
                b2->Unlock2D();
            }
            else
            {
                DWORD max = 0, cur = 0;
                if (SUCCEEDED(buf->Lock(&p, &max, &cur)))
                {
                    pitch = g_stride > 0 ? g_stride : (LONG)g_w;
                    Publica(p, p + (size_t)pitch * g_hAl, pitch);
                    buf->Unlock();
                }
            }
            Rel(b2); Rel(buf);
        }
        if (propias) Rel(ob.pSample);
    }
}

bool AvIniciar()
{
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(MFStartup(MF_VERSION, MFSTARTUP_LITE))) { AvLog("E", "Video: MFStartup"); return false; }
    uint64_t total = kDataOff + 3ull * kSlotBytes;
    g_map = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, (DWORD)(total >> 32), (DWORD)total, L"Local\\CePuentePs5Video");
    if (!g_map) { AvLog("E", "Video: no se pudo crear la memoria compartida"); return false; }
    g_base = (uint8_t*)MapViewOfFile(g_map, FILE_MAP_ALL_ACCESS, 0, 0, 0);
    if (!g_base) return false;
    g_hdr = (VidHdr*)g_base;
    memset(g_hdr, 0, sizeof *g_hdr);
    g_hdr->version = 1; g_hdr->nslots = 3; g_hdr->slotBytes = kSlotBytes; g_hdr->latest = -1; g_hdr->reading = -1; g_hdr->writerPid = (LONG)GetCurrentProcessId();
    MemoryBarrier();
    g_hdr->magic = kMagic;
    g_ev = CreateEventW(nullptr, FALSE, FALSE, L"Local\\CePuentePs5VideoEv");
    AvLog("I", "Video: memoria compartida lista (3 ranuras NV12)");
    return true;
}

void AvReiniciar()
{
    std::lock_guard<std::mutex> lk(g_vmx);
    g_errores = 0;
    CreaDecoder();
}

void AvVideo(const uint8_t* data, size_t n)
{
    std::lock_guard<std::mutex> lk(g_vmx);
    if (!g_mft && !CreaDecoder()) return;
    IMFMediaBuffer* b = nullptr; IMFSample* s = nullptr;
    if (FAILED(MFCreateMemoryBuffer((DWORD)n, &b))) return;
    BYTE* p = nullptr; b->Lock(&p, nullptr, nullptr); memcpy(p, data, n); b->Unlock(); b->SetCurrentLength((DWORD)n);
    MFCreateSample(&s); s->AddBuffer(b);
    s->SetSampleTime(g_t); s->SetSampleDuration(166667); g_t += 166667;
    HRESULT hr = g_mft->ProcessInput(0, s, 0);
    if (hr == MF_E_NOTACCEPTING) { Saca(); hr = g_mft->ProcessInput(0, s, 0); }
    if (FAILED(hr) && ++g_errores < 5) { char e[80]; _snprintf_s(e, sizeof e, _TRUNCATE, "Video: ProcessInput 0x%08lX", (unsigned long)hr); AvLog("E", e); }
    Rel(s); Rel(b);
    Saca();
}

// ------------------------------------------------------------------------------------------------ sonido
static std::mutex g_amx;
static OpusDecoder* g_opus;
static IAudioClient* g_ac;
static IAudioRenderClient* g_rc;
static UINT32 g_bufFrames, g_rate = 48000, g_ch = 2;
static bool g_arrancado;
static volatile LONG g_vol = 100;
static int16_t g_pcm[5760 * 8];

static void AudioCierra()
{
    if (g_ac && g_arrancado) g_ac->Stop();
    Rel(g_rc); Rel(g_ac); g_arrancado = false;
    if (g_opus) { opus_decoder_destroy(g_opus); g_opus = nullptr; }
}

void AvAudioCab(int canales, int hz)
{
    std::lock_guard<std::mutex> lk(g_amx);
    AudioCierra();
    g_ch = canales > 0 && canales <= 8 ? canales : 2; g_rate = hz > 0 ? hz : 48000;
    int err = 0;
    g_opus = opus_decoder_create((opus_int32)g_rate, (int)g_ch, &err);
    if (!g_opus) { AvLog("E", "Sonido: libopus no arranca"); return; }
    IMMDeviceEnumerator* en = nullptr; IMMDevice* dev = nullptr;
    if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&en)))) return;
    if (SUCCEEDED(en->GetDefaultAudioEndpoint(eRender, eConsole, &dev)) && SUCCEEDED(dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, (void**)&g_ac)))
    {
        WAVEFORMATEX wf = {}; wf.wFormatTag = WAVE_FORMAT_PCM; wf.nChannels = (WORD)g_ch; wf.nSamplesPerSec = g_rate; wf.wBitsPerSample = 16;
        wf.nBlockAlign = (WORD)(g_ch * 2); wf.nAvgBytesPerSec = g_rate * wf.nBlockAlign;
        HRESULT hr = g_ac->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY, 1000000, 0, &wf, nullptr);
        if (SUCCEEDED(hr)) { g_ac->GetBufferSize(&g_bufFrames); g_ac->GetService(IID_PPV_ARGS(&g_rc)); }
        if (!g_rc) { char e[80]; _snprintf_s(e, sizeof e, _TRUNCATE, "Sonido: WASAPI 0x%08lX", (unsigned long)hr); AvLog("E", e); Rel(g_ac); }
        else { char b[120]; _snprintf_s(b, sizeof b, _TRUNCATE, "Sonido: %u canales a %u Hz, Opus -> WASAPI (cola de %u muestras)", g_ch, g_rate, g_bufFrames); AvLog("I", b); }
    }
    Rel(dev); Rel(en);
}

void AvAudio(const uint8_t* data, size_t n)
{
    std::lock_guard<std::mutex> lk(g_amx);
    if (!g_opus || !g_rc) return;
    int fr = opus_decode(g_opus, data, (opus_int32)n, g_pcm, 5760, 0);
    if (fr <= 0) return;
    LONG v = g_vol;
    if (v < 100) { int tot = fr * (int)g_ch; for (int i = 0; i < tot; i++) g_pcm[i] = (int16_t)(g_pcm[i] * v / 100); }
    UINT32 pad = 0; if (FAILED(g_ac->GetCurrentPadding(&pad))) return;
    if (pad > g_rate * 80 / 1000) return;   // (mas de 80 ms en cola: se tira, mejor un corte que retraso)
    UINT32 libre = g_bufFrames - pad, w = (UINT32)fr < libre ? (UINT32)fr : libre;
    BYTE* p = nullptr;
    if (w > 0 && SUCCEEDED(g_rc->GetBuffer(w, &p))) { memcpy(p, g_pcm, (size_t)w * g_ch * 2); g_rc->ReleaseBuffer(w, 0); }
    if (!g_arrancado && pad + w >= g_rate * 20 / 1000) { g_ac->Start(); g_arrancado = true; }
}

int AvImagenes() { return g_hdr ? (int)g_hdr->frames : 0; }

void AvVolumen(int pct) { InterlockedExchange(&g_vol, pct < 0 ? 0 : pct > 100 ? 100 : pct); }

void AvFin()
{
    { std::lock_guard<std::mutex> lk(g_amx); AudioCierra(); }
    { std::lock_guard<std::mutex> lk(g_vmx); Rel(g_out); Rel(g_mft); }
    if (g_hdr) { g_hdr->writerPid = 0; g_hdr->latest = -1; }
    if (g_base) UnmapViewOfFile(g_base);
    if (g_map) CloseHandle(g_map);
    if (g_ev) CloseHandle(g_ev);
    g_base = nullptr; g_hdr = nullptr; g_map = g_ev = nullptr;
    MFShutdown();
}
