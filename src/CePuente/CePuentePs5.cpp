// CePuentePs5.cpp - 1.3.5 ronda 13 (MANDO). Proceso auxiliar de ConsoleEnhancer: el PUENTE de mando a la PS5 (Remote Play).
//
// Que hace
//   El PC normalmente no ve el mando (va a la consola). Con este auxiliar, el mando que SI ve el PC (XInput, o HID DualSense / DualShock 4) se
//   reenvia a la PS5 por Remote Play (libchiaki, de chiaki-ng) y, a la vez, su STICK DERECHO se publica en memoria compartida para el motor
//   (Timewarp 2D y baja latencia de Enhanced FG: src\Motor\Engine\EngineTimewarp.cs, EngineFgEnhancedMando.cs).
//   La sesion es SIN video ni audio (CHIAKI_AUDIO_VIDEO_DISABLED, perfil minimo 360p / 30): solo entrada. La imagen sigue llegando por la
//   capturadora HDMI, como siempre.
//
// Por que un proceso aparte
//   - libchiaki es AGPL-3.0 (con la excepcion de OpenSSL): enlazada SOLO aqui. ConsoleEnhancer.exe y el motor la cargan nunca. Este fichero
//     (y src\CePuente\*) se ofrece, con el texto de la licencia, bajo AGPL-3.0-only (ver THIRD-PARTY.md / INTEGRACION_3.md).
//   - aislar fallos: si la red o libchiaki se cuelgan, la app y el motor siguen.
//
// Lineas de mando (todas escriben lineas "CE-PUENTE <evento> <texto>" por la salida estandar, UTF-8, para el lanzador)
//   CePuentePs5.exe estado [--dir D]                      lo guardado y si hay credenciales (nada se descifra a la salida)
//   CePuentePs5.exe emparejar --host IP --pin 12345678 --cuenta BASE64 [--ps4] [--dir D]
//   CePuentePs5.exe olvidar [--dir D]                     borra las credenciales
//   CePuentePs5.exe pad [--dir D]                         3 s de lectura del mando (diagnostico, sin red)
//   CePuentePs5.exe ejecutar [--host IP] [--padre PID] [--sin-consola] [--depura] [--dir D]
//   Con "ejecutar" en marcha el lanzador le habla por la entrada estandar (una orden por linea):
//     salir               para y sale (tambien si se cierra la entrada o muere el lanzador)
//     silencio 1 | 0      1: el mando es de la APP (menu de ajustes abierto, teclado en pantalla, modo PC...): a la PS5 va un estado NEUTRO
//                         (botones soltados, sticks y gatillos a 0) y el stick derecho que se publica al motor tambien es 0. 0: el mando vuelve a la PS5;
//                         lo que ya estuviera pulsado al volver (el boton con el que se cerro el menu) NO cuenta hasta soltarse. El estado de silencio
//                         lo reenvia el lanzador al arrancar el auxiliar.
//     mando <id>          que mando es el de la PS5: xi:N (XInput, hueco N), hid:<ruta> (DualSense / DualShock 4 por HID), ninguno, o "-" (el primero que se vea, como
//                         antes). Se aplica al instante; si el mando elegido no esta, se envia neutro hasta que vuelva ("sin-mando" / "mando" por la salida).
//     pad-falso off | <botones hex> <lx> <ly> <rx> <ry> <l2> <r2>   (SOLO PARA PROBAR: un mando inventado; con --depura se ve lo que se enviaria)
//   El boton PS / Guia NUNCA se reenvia al pulsarlo (lo usa la app: abre el menu); mantenido 1,0 s o mas se reenvia como boton PS a la PS5.
//        la sesion + el mando + la memoria compartida; termina con "salir" por la entrada estandar, al morir el padre, o con Ctrl+C.
//        --sin-consola: solo lee el mando y publica el stick (sin PS5): el motor puede usar el Timewarp con un mando del PC.
//
// Credenciales: ps5.cred en --dir (por defecto %LOCALAPPDATA%\ConsoleEnhancer\puente), TODO el contenido cifrado con DPAPI (usuario de Windows,
// con entropia propia). Nada de la clave de registro va a un registro de texto ni a la linea de mando.
//
// Compilacion: build_puente.bat. Sin CE_CON_CHIAKI (no hay libchiaki) se compila la version SIN red: el mando, la memoria compartida, el
// DPAPI y las ordenes funcionan; "emparejar" dice que falta libchiaki y "ejecutar" (sin --sin-consola) tambien.
//
// SPDX-License-Identifier: AGPL-3.0-only
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <winsock2.h>   // (antes que windows.h: el estado de la consola, EstadoConsola)
#include <ws2tcpip.h>
#include <windows.h>
#include <mmsystem.h>
#include <wincrypt.h>
#include <setupapi.h>
#include <hidsdi.h>
#include <hidpi.h>
#include <bluetoothapis.h>
#include <shlobj.h>
#include <stdio.h>
#include <stdarg.h>
#include <math.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <string>
#include <vector>
#include <map>
#include <atomic>
#include <thread>

#ifdef CE_CON_CHIAKI
extern "C" {
#include <chiaki/common.h>
#include <chiaki/log.h>
#include <chiaki/session.h>
#include <chiaki/regist.h>
#include <chiaki/controller.h>
#include <chiaki/takion.h>
#include <chiaki/orientation.h>
}
#endif

#include <mutex>
#include <cmath>
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "setupapi.lib")
#pragma comment(lib, "hid.lib")
#pragma comment(lib, "bthprops.lib")
#pragma comment(lib, "winmm.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")

// ------------------------------------------------------------------------------------------------ salida
static void Say(const char* ev, const char* fmt, ...)
{
    char buf[1024];
    va_list ap; va_start(ap, fmt); _vsnprintf_s(buf, sizeof buf, _TRUNCATE, fmt, ap); va_end(ap);
    printf("CE-PUENTE %s %s\n", ev, buf);
    fflush(stdout);
}

// ------------------------------------------------------------------------------------------------ memoria compartida (con el motor)
// Debe coincidir con EngineTimewarp.cs (TwShm). 64 bytes. seq par = coherente (seqlock: el escritor lo pone impar mientras escribe).
#pragma pack(push, 1)
struct PuenteShm
{
    uint32_t magic;      // 'CEPB' = 0x42504543
    uint32_t version;    // 1
    volatile uint32_t seq;
    uint32_t flags;      // bit0 auxiliar vivo, bit1 hay mando, bit2 sesion con la PS5 conectada, bit3 stick valido (publicado ahora)
    int64_t  qpc;        // QueryPerformanceCounter de la ultima lectura del mando
    int64_t  qpcFreq;
    float    rx, ry, lx, ly;   // -1..1, arriba y derecha positivos (sin zona muerta: la pone el motor)
    uint32_t buttons;    // bits de chiaki
    uint32_t pid;
};
#pragma pack(pop)
static_assert(sizeof(PuenteShm) == 56, "PuenteShm");

static const char* kShmName = "Local\\CE_PuentePs5_Stick_v1";
static PuenteShm* g_shm = nullptr;
static HANDLE g_shmH = nullptr;

static bool ShmOpen()
{
    g_shmH = CreateFileMappingA(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, 64, kShmName);
    if (!g_shmH) return false;
    g_shm = (PuenteShm*)MapViewOfFile(g_shmH, FILE_MAP_ALL_ACCESS, 0, 0, 64);
    if (!g_shm) return false;
    memset(g_shm, 0, 64);
    g_shm->magic = 0x42504543u; g_shm->version = 1; g_shm->pid = GetCurrentProcessId();
    LARGE_INTEGER f; QueryPerformanceFrequency(&f); g_shm->qpcFreq = f.QuadPart;
    g_shm->flags = 1;
    return true;
}

static void ShmWrite(float rx, float ry, float lx, float ly, uint32_t buttons, uint32_t flags)
{
    if (!g_shm) return;
    g_shm->seq++; MemoryBarrier();
    LARGE_INTEGER t; QueryPerformanceCounter(&t);
    g_shm->qpc = t.QuadPart; g_shm->rx = rx; g_shm->ry = ry; g_shm->lx = lx; g_shm->ly = ly; g_shm->buttons = buttons; g_shm->flags = flags;
    MemoryBarrier(); g_shm->seq++;
}

// ------------------------------------------------------------------------------------------------ el mando
// Estado en la convencion de chiaki: arriba = Y negativo; botones de chiaki. (El stick para el motor: arriba positivo.)
static const uint32_t B_CROSS = 1u << 0, B_MOON = 1u << 1, B_BOX = 1u << 2, B_PYRAMID = 1u << 3, B_LEFT = 1u << 4, B_RIGHT = 1u << 5,
                      B_UP = 1u << 6, B_DOWN = 1u << 7, B_L1 = 1u << 8, B_R1 = 1u << 9, B_L3 = 1u << 10, B_R3 = 1u << 11,
                      B_OPTIONS = 1u << 12, B_SHARE = 1u << 13, B_TOUCH = 1u << 14, B_PS = 1u << 15;

struct PadState { uint32_t buttons = 0; uint8_t l2 = 0, r2 = 0; int16_t lx = 0, ly = 0, rx = 0, ry = 0; bool present = false; bool ds = false;
    // (1.3.13) solo con los informes completos del DualSense: giroscopio, acelerometro y los dos dedos del panel tactil
    bool full = false; int16_t gx = 0, gy = 0, gz = 0, ax = 0, ay = 0, az = 0; uint32_t ts = 0;
    struct Dedo { uint8_t on = 0, id = 0; uint16_t x = 0, y = 0; } t[2]; };

static int16_t Clamp16(int v) { return (int16_t)(v < -32768 ? -32768 : v > 32767 ? 32767 : v); }
static int16_t Axis8(uint8_t v) { return Clamp16((int)v * 257 - 32768); }   // 0..255 (abajo = 255) -> chiaki (abajo positivo)

// ---- XInput (dinamico) ----
struct XState { DWORD packet; WORD buttons; BYTE lt, rt; SHORT lx, ly, rx, ry; };
typedef DWORD (WINAPI* XGetStateFn)(DWORD, XState*);
static XGetStateFn g_xget = nullptr;
static bool g_xEx = false;
static int g_xslot = -1;
static int g_xwant = -1;                   // orden "mando xi:N": solo ese hueco de XInput
static std::string g_hidWant;              // orden "mando hid:ruta": solo ese HID (ruta normalizada)
static std::mutex g_selMx; static std::string g_sel = "-"; static volatile LONG g_selVer = 0;
static DWORD g_xlastScan = 0;

static bool ReadXInput(PadState& p)
{
    if (!g_xget)
    {
        HMODULE m = LoadLibraryA("xinput1_4.dll");
        if (!m) m = LoadLibraryA("xinput9_1_0.dll");
        if (!m) return false;
        g_xget = (XGetStateFn)GetProcAddress(m, (LPCSTR)100);   // XInputGetStateEx: da tambien la Guia (0x0400)
        g_xEx = g_xget != nullptr;
        if (!g_xget) g_xget = (XGetStateFn)GetProcAddress(m, "XInputGetState");
        if (!g_xget) return false;
    }
    XState st;
    if (g_xwant >= 0)   // (el mando de la PS5 es este hueco, y solo este)
    {
        g_xslot = g_xwant;
        if (g_xget((DWORD)g_xslot, &st) != 0) return false;
    }
    else if (g_xslot < 0 || g_xget((DWORD)g_xslot, &st) != 0)
    {
        g_xslot = -1;
        DWORD now = GetTickCount();
        if (now - g_xlastScan < 1000) return false;   // el sondeo de los huecos vacios es lento: una vez por segundo
        g_xlastScan = now;
        for (DWORD u = 0; u < 4; u++) if (g_xget(u, &st) == 0) { g_xslot = (int)u; break; }
        if (g_xslot < 0) return false;
    }
    uint32_t b = 0; WORD x = st.buttons;
    if (x & 0x0001) b |= B_UP;   if (x & 0x0002) b |= B_DOWN;  if (x & 0x0004) b |= B_LEFT; if (x & 0x0008) b |= B_RIGHT;
    if (x & 0x0010) b |= B_OPTIONS; if (x & 0x0020) b |= B_SHARE; if (x & 0x0040) b |= B_L3; if (x & 0x0080) b |= B_R3;
    if (x & 0x0100) b |= B_L1;   if (x & 0x0200) b |= B_R1;
    if (x & 0x1000) b |= B_CROSS; if (x & 0x2000) b |= B_MOON; if (x & 0x4000) b |= B_BOX; if (x & 0x8000) b |= B_PYRAMID;
    if (g_xEx && (x & 0x0400)) b |= B_PS;   // (la Guia: no se reenvia al pulsarla; ver Efectivo)
    p.buttons = b; p.l2 = st.lt; p.r2 = st.rt;
    p.lx = st.lx; p.ly = Clamp16(-(int)st.ly); p.rx = st.rx; p.ry = Clamp16(-(int)st.ry);
    p.present = true;
    return true;
}

// ---- HID Sony (DualSense, DualSense Edge, DualShock 4): mismo orden que src\Lanzador\Mandos.cs ----
struct HidPad
{
    HANDLE h = INVALID_HANDLE_VALUE;
    USHORT vid = 0, pid = 0;
    int kind = 0;            // 1 = DS4, 2 = DualSense
    DWORD repLen = 64, featLen = 64;
    std::wstring path;
    std::vector<uint8_t> buf;
    OVERLAPPED ov{};
    bool pending = false;
    PadState st;
};
static HidPad g_hid;
// la ruta de un dispositivo HID sin mayusculas ni el GUID del final (la de Raw Input de la app y la de SetupDi son la misma salvo eso)
static std::string NormPath(const wchar_t* w)
{
    std::string s;
    for (; *w; w++) s += (char)(*w < 128 ? tolower((int)*w) : '?');
    size_t q = s.find("#{"); if (q != std::string::npos) s.resize(q);
    return s;
}
static DWORD g_hidScan = 0;

// (1.3.13) Un DualSense por Bluetooth manda el informe corto (sin la mayoria de los botones como llegan aqui) hasta que alguien le lee el
// informe de calibracion (0x05). La peticion puede tardar o fallar con el mando recien conectado: en otro hilo y, mientras sigan llegando
// informes cortos, otra vez cada 3 s
// calibracion de movimiento del informe 0x05: grados/s = (valor - cero) * escala; g = (valor - cero) * escala. Sin ella, la nominal
static float g_gCero[3] = { 0, 0, 0 }, g_gEsc[3] = { 1 / 16.4f, 1 / 16.4f, 1 / 16.4f };
static float g_aCero[3] = { 0, 0, 0 }, g_aEsc[3] = { 1 / 8192.f, 1 / 8192.f, 1 / 8192.f };
static void Calibra(const uint8_t* b)
{
    auto s = [b](int o) { return (int)(int16_t)(b[o] | (b[o + 1] << 8)); };
    int velocidad = s(19) + s(21);
    for (int i = 0; i < 3; i++)
    {
        int cero = s(1 + 2 * i), rango = abs(s(7 + 4 * i) - cero) + abs(s(9 + 4 * i) - cero);
        float e = rango > 0 ? (float)velocidad / rango : 0;
        if (e > 0.03f && e < 0.12f) { g_gCero[i] = (float)cero; g_gEsc[i] = e; }
        int mas = s(23 + 4 * i), menos = s(25 + 4 * i), r = mas - menos;
        if (r > 12000 && r < 21000) { g_aCero[i] = mas - r / 2.0f; g_aEsc[i] = 2.0f / r; }
    }
}

// ---- (1.3.13) lo que la PS5 manda al DualSense: vibracion, gatillos adaptativos, barra de luz y numero de jugador ----
struct Salida
{
    std::mutex mx; std::wstring ruta; DWORD largo = 0; bool bt = false;
    uint8_t motorI = 0, motorD = 0, hapI = 0, hapD = 0; DWORD hapAt = 0;
    uint8_t gatI[11] = { 5 }, gatD[11] = { 5 }, rgb[3] = { 0, 0, 0 }, jugador = 0;
    bool vibra = false, gatillos = false, luz = true, hayJugador = false, cambio = false, callado = false;
    // (1.3.13) la barra de luz (orden "luz ps5 B" o "luz R G Bl B", B = brillo en %): el color de la PS5 o uno fijo
    bool colorPs5 = true; uint8_t fijo[3] = { 0, 0, 0 }; int brillo = 100;
};
// El color que toca. Con el de la PS5 y sin color suyo (o al cerrarse): el azul de siempre (sin luz el mando parecia apagado)
static void ColorLuz(const Salida& s, bool fin, uint8_t* c)
{
    static const uint8_t azul[3] = { 0, 40, 255 };
    const uint8_t* b = !s.colorPs5 ? s.fijo : (!fin && (s.rgb[0] || s.rgb[1] || s.rgb[2])) ? s.rgb : azul;
    for (int i = 0; i < 3; i++) c[i] = (uint8_t)(b[i] * s.brillo / 100);
}
static Salida g_sal;
static std::atomic<bool> g_salFin{ false };
static uint32_t Crc32(uint32_t c, const uint8_t* p, size_t n)
{
    for (size_t i = 0; i < n; i++) { c ^= p[i]; for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320u & (0u - (c & 1u))); }
    return c;
}
// (1.3.13; "que cuando se apague una consola se apague [el mando] si esta conectado por remote") El DualSense por Bluetooth se apaga solo
// al cortar su conexion (como hace DS4Windows: IOCTL_BTH_DISCONNECT_DEVICE en la radio con la direccion del mando, que es su numero de
// serie de HID). No toca el emparejamiento: se enciende otra vez con el boton PS. Por cable no se puede. soloMirar = pruebas
static void ApagaMando(const char* porque, bool soloMirar)
{
    std::wstring ruta; bool bt;
    { std::lock_guard<std::mutex> lk(g_sal.mx); ruta = g_sal.ruta; bt = g_sal.bt; }
    if (ruta.empty()) { Say("apagar-mando", "no-hay-dualsense"); return; }
    if (!bt) { Say("apagar-mando", "por-cable"); return; }
    unsigned long long dir = 0; int cifras = 0;
    HANDLE m = CreateFileW(ruta.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (m != INVALID_HANDLE_VALUE)
    {
        wchar_t sn[64] = { 0 };
        if (HidD_GetSerialNumberString(m, sn, sizeof sn - sizeof(wchar_t)))
            for (const wchar_t* p = sn; *p; p++)
            {
                int v = *p >= L'0' && *p <= L'9' ? *p - L'0' : *p >= L'a' && *p <= L'f' ? *p - L'a' + 10 : *p >= L'A' && *p <= L'F' ? *p - L'A' + 10 : -1;
                if (v >= 0) { dir = (dir << 4) | (unsigned)v; cifras++; }
            }
        CloseHandle(m);
    }
    if (cifras != 12) { Say("apagar-mando", "sin-direccion"); return; }
    int radios = 0; bool hecho = false;
    BLUETOOTH_FIND_RADIO_PARAMS bp = { sizeof bp }; HANDLE radio = nullptr;
    HBLUETOOTH_RADIO_FIND f = BluetoothFindFirstRadio(&bp, &radio);
    if (f)
    {
        do
        {
            radios++;
            if (!soloMirar && !hecho) { DWORD n = 0; hecho = DeviceIoControl(radio, 0x41000C, &dir, sizeof dir, nullptr, 0, &n, nullptr) != 0; }
            CloseHandle(radio);
        } while (BluetoothFindNextRadio(f, &radio));
        BluetoothFindRadioClose(f);
    }
    if (hecho) { std::lock_guard<std::mutex> lk(g_sal.mx); g_sal.ruta.clear(); }   // (que el hilo de salida no le escriba mientras se va)
    Say("apagar-mando", "%s radios=%d (%s)", soloMirar ? "prueba" : hecho ? "apagado" : "no-se-pudo", radios, porque);
}

static void SalidaHilo()
{
    HANDLE h = INVALID_HANDLE_VALUE; std::wstring abierta, conLuz; uint8_t seq = 0; bool luzIniciada = false; int ultBien = -1; uint8_t ultI = 0, ultD = 0; bool ultCallado = false; DWORD ultLuz = 0;
    while (true)
    {
        bool fin = g_salFin.load();
        std::vector<uint8_t> r; std::wstring ruta;
        {
            std::lock_guard<std::mutex> lk(g_sal.mx);
            DWORD now = GetTickCount();
            uint8_t hi = now - g_sal.hapAt < 120 ? g_sal.hapI : 0, hd = now - g_sal.hapAt < 120 ? g_sal.hapD : 0;
            bool callado = g_sal.callado || fin;
            uint8_t mi = callado ? 0 : (g_sal.motorI > hi ? g_sal.motorI : hi), md = callado ? 0 : (g_sal.motorD > hd ? g_sal.motorD : hd);
            bool usado = g_sal.vibra || g_sal.gatillos || g_sal.luz || g_sal.hayJugador;
            if (g_sal.ruta != conLuz) { conLuz = g_sal.ruta; luzIniciada = false; }
            if (now - ultLuz > 1000 || fin) g_sal.cambio = true;   // (la luz se repite cada segundo: si el mando se la quita, vuelve)
            if (usado && !g_sal.ruta.empty() && (g_sal.cambio || mi != ultI || md != ultD || callado != ultCallado))
            {
                g_sal.cambio = false; ultI = mi; ultD = md; ultCallado = callado;
                ruta = g_sal.ruta;
                size_t min = g_sal.bt ? 78 : 48;
                r.assign(g_sal.largo > min ? g_sal.largo : min, 0);
                uint8_t* c;
                if (g_sal.bt) { r[0] = 0x31; r[1] = (uint8_t)(seq << 4); r[2] = 0x10; c = &r[3]; seq = (seq + 1) & 15; }
                else { r[0] = 0x02; c = &r[1]; }
                bool preparar = !luzIniciada;   // (primero, sola, la orden de tomar la barra de luz; el color va en el informe siguiente)
                if (preparar) { c[38] |= 0x02; c[41] = 0x02; luzIniciada = true; g_sal.cambio = true; }
                if (g_sal.vibra) { c[0] |= 0x03; c[38] |= 0x04; c[2] = md; c[3] = mi; }
                if (g_sal.gatillos)
                {
                    c[0] |= 0x0C;
                    if (callado) { c[10] = 0x05; c[21] = 0x05; } else { memcpy(c + 10, g_sal.gatD, 11); memcpy(c + 21, g_sal.gatI, 11); }
                }
                if (g_sal.luz && !preparar) { c[1] |= 0x04; ColorLuz(g_sal, fin, c + 44); ultLuz = now; }
                if (g_sal.hayJugador) { c[1] |= 0x10; c[43] = g_sal.jugador; }
                if (g_sal.bt)
                {
                    uint8_t semilla = 0xA2;
                    uint32_t crc = ~Crc32(Crc32(0xFFFFFFFFu, &semilla, 1), r.data(), 74);
                    for (int i = 0; i < 4; i++) r[74 + i] = (uint8_t)(crc >> (8 * i));
                }
            }
        }
        if (!r.empty())
        {
            if (h == INVALID_HANDLE_VALUE || abierta != ruta)
            {
                if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
                h = CreateFileW(ruta.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr); abierta = ruta;
            }
            DWORD w = 0;
            bool bien = h != INVALID_HANDLE_VALUE && WriteFile(h, r.data(), (DWORD)r.size(), &w, nullptr);
            if ((bien ? 1 : 0) != ultBien) { ultBien = bien ? 1 : 0; Say("salida", bien ? "al-mando ok" : "al-mando error %lu", bien ? 0ul : GetLastError()); }
            if (!bien && h != INVALID_HANDLE_VALUE) { CloseHandle(h); h = INVALID_HANDLE_VALUE; }
        }
        if (fin) break;
        Sleep(8);
    }
    if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
}

static std::atomic<bool> g_pidiendo{ false };
static DWORD g_pedido = 0;
static void PideCompleto(const std::wstring& path, DWORD featLen)
{
    DWORD now = GetTickCount();
    if (g_pidiendo.load() || (g_pedido != 0 && now - g_pedido < 3000)) return;
    g_pedido = now; g_pidiendo = true;
    std::thread([path, featLen]
    {
        HANDLE f = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
        if (f != INVALID_HANDLE_VALUE)
        {
            std::vector<uint8_t> b(featLen > 64 ? featLen : 64, 0); b[0] = 0x05;
            if (HidD_GetFeature(f, b.data(), (ULONG)b.size())) Calibra(b.data());
            CloseHandle(f);
        }
        g_pidiendo = false;
    }).detach();
}

static void ParseSony(HidPad& d, const uint8_t* r, DWORD n)
{
    const uint8_t *lx, *ly, *rx, *ry, *b0, *b1, *b2, *l2, *r2;
    DWORD o;
    if (d.kind == 1)
    {
        if (r[0] == 0x01 && n >= 10) o = 1; else if (r[0] == 0x11 && n >= 12) o = 3; else return;
        lx = r + o; ly = r + o + 1; rx = r + o + 2; ry = r + o + 3; b0 = r + o + 4; b1 = r + o + 5; b2 = r + o + 6; l2 = r + o + 7; r2 = r + o + 8;
    }
    else
    {
        // (1.3.13) por Bluetooth el informe corto 0x01 llega rellenado hasta repLen (78): con "n >= 64" se leia como el de cable y solo
        // iban los sticks. El de cable es el del dispositivo de informes de 64 bytes
        if (r[0] == 0x01 && n >= 64 && d.repLen == 64) { lx = r + 1; ly = r + 2; rx = r + 3; ry = r + 4; b0 = r + 8; b1 = r + 9; b2 = r + 10; l2 = r + 5; r2 = r + 6; }
        else if (r[0] == 0x31 && n >= 12) { lx = r + 2; ly = r + 3; rx = r + 4; ry = r + 5; b0 = r + 9; b1 = r + 10; b2 = r + 11; l2 = r + 6; r2 = r + 7; }
        else if (r[0] == 0x01 && n >= 10) { lx = r + 1; ly = r + 2; rx = r + 3; ry = r + 4; b0 = r + 5; b1 = r + 6; b2 = r + 7; l2 = r + 8; r2 = r + 9; if (d.repLen != 64) PideCompleto(d.path, d.featLen); }
        else return;
    }
    uint32_t b = 0;
    switch (*b0 & 0x0F)   // 0 arriba, en el sentido del reloj; 8 = suelto
    {
        case 0: b |= B_UP; break; case 1: b |= B_UP | B_RIGHT; break; case 2: b |= B_RIGHT; break; case 3: b |= B_DOWN | B_RIGHT; break;
        case 4: b |= B_DOWN; break; case 5: b |= B_DOWN | B_LEFT; break; case 6: b |= B_LEFT; break; case 7: b |= B_UP | B_LEFT; break;
    }
    if (*b0 & 0x10) b |= B_BOX; if (*b0 & 0x20) b |= B_CROSS; if (*b0 & 0x40) b |= B_MOON; if (*b0 & 0x80) b |= B_PYRAMID;
    if (*b1 & 0x01) b |= B_L1; if (*b1 & 0x02) b |= B_R1; if (*b1 & 0x10) b |= B_SHARE; if (*b1 & 0x20) b |= B_OPTIONS;
    if (*b1 & 0x40) b |= B_L3; if (*b1 & 0x80) b |= B_R3;
    if (*b2 & 0x01) b |= B_PS; if (*b2 & 0x02) b |= B_TOUCH;
    d.st.buttons = b; d.st.l2 = *l2; d.st.r2 = *r2;
    d.st.lx = Axis8(*lx); d.st.ly = Axis8(*ly); d.st.rx = Axis8(*rx); d.st.ry = Axis8(*ry);   // chiaki: abajo positivo, como el HID
    d.st.present = true; d.st.ds = d.kind == 2;
    // (1.3.13) movimiento y panel tactil: en los informes completos (los datos empiezan en r+1 por cable y en r+2 por Bluetooth)
    const uint8_t* q = nullptr;
    if (d.kind == 2 && r[0] == 0x31 && n >= 42) q = r + 2; else if (d.kind == 2 && r[0] == 0x01 && d.repLen == 64 && n >= 41) q = r + 1;
    d.st.full = q != nullptr;
    if (q)
    {
        auto s16 = [q](int o) { return (int16_t)(q[o] | (q[o + 1] << 8)); };
        d.st.gx = s16(15); d.st.gy = s16(17); d.st.gz = s16(19); d.st.ax = s16(21); d.st.ay = s16(23); d.st.az = s16(25);
        d.st.ts = (uint32_t)q[27] | ((uint32_t)q[28] << 8) | ((uint32_t)q[29] << 16) | ((uint32_t)q[30] << 24);
        for (int i = 0; i < 2; i++)
        {
            const uint8_t* t = q + 32 + 4 * i;
            d.st.t[i].on = (t[0] & 0x80) ? 0 : 1; d.st.t[i].id = t[0] & 0x7F;
            d.st.t[i].x = (uint16_t)(t[1] | ((t[2] & 0x0F) << 8)); d.st.t[i].y = (uint16_t)((t[2] >> 4) | (t[3] << 4));
        }
    }
}

static void HidClose(HidPad& d)
{
    if (d.h != INVALID_HANDLE_VALUE) { CancelIo(d.h); CloseHandle(d.h); }
    if (d.ov.hEvent) CloseHandle(d.ov.hEvent);
    d = HidPad();
}

static void HidScan(HidPad& d)
{
    GUID g; HidD_GetHidGuid(&g);
    HDEVINFO set = SetupDiGetClassDevsW(&g, nullptr, nullptr, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
    if (set == INVALID_HANDLE_VALUE) return;
    SP_DEVICE_INTERFACE_DATA di; di.cbSize = sizeof di;
    for (DWORD i = 0; SetupDiEnumDeviceInterfaces(set, nullptr, &g, i, &di); i++)
    {
        DWORD need = 0;
        SetupDiGetDeviceInterfaceDetailW(set, &di, nullptr, 0, &need, nullptr);
        if (need == 0) continue;
        std::vector<uint8_t> mem(need);
        SP_DEVICE_INTERFACE_DETAIL_DATA_W* det = (SP_DEVICE_INTERFACE_DETAIL_DATA_W*)mem.data();
        det->cbSize = sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W);
        if (!SetupDiGetDeviceInterfaceDetailW(set, &di, det, need, nullptr, nullptr)) continue;
        if (!g_hidWant.empty() && NormPath(det->DevicePath) != g_hidWant) continue;   // (orden "mando hid:ruta")
        HANDLE h = CreateFileW(det->DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (h == INVALID_HANDLE_VALUE) h = CreateFileW(det->DevicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (h == INVALID_HANDLE_VALUE) continue;
        HIDD_ATTRIBUTES at; at.Size = sizeof at;
        int kind = 0;
        if (HidD_GetAttributes(h, &at) && at.VendorID == 0x054C)
        {
            if (at.ProductID == 0x05C4 || at.ProductID == 0x09CC) kind = 1;
            else if (at.ProductID == 0x0CE6 || at.ProductID == 0x0DF2) kind = 2;
        }
        PHIDP_PREPARSED_DATA pp = nullptr; HIDP_CAPS caps{}; bool gamepad = false;
        if (kind && HidD_GetPreparsedData(h, &pp)) { if (HidP_GetCaps(pp, &caps) == HIDP_STATUS_SUCCESS) gamepad = caps.UsagePage == 1 && (caps.Usage == 5 || caps.Usage == 4); HidD_FreePreparsedData(pp); }
        if (!kind || !gamepad || caps.InputReportByteLength < 10) { CloseHandle(h); continue; }
        d.h = h; d.vid = at.VendorID; d.pid = at.ProductID; d.kind = kind; d.repLen = caps.InputReportByteLength; d.path = det->DevicePath; d.featLen = caps.FeatureReportByteLength;
        if (kind == 2)
        {
            { std::lock_guard<std::mutex> lk(g_sal.mx); g_sal.ruta = d.path; g_sal.largo = caps.OutputReportByteLength; g_sal.bt = caps.InputReportByteLength != 64; g_sal.cambio = true; }
            if (caps.InputReportByteLength == 64) PideCompleto(d.path, d.featLen);   // (por cable: solo para la calibracion)
        }
        d.buf.assign(d.repLen, 0); d.ov = OVERLAPPED(); d.ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr); d.pending = false;
        break;
    }
    SetupDiDestroyDeviceInfoList(set);
}

// ultimo estado leido (la lectura pendiente se rearma sola); false = sin mando HID
static bool ReadHid(PadState& p)
{
    HidPad& d = g_hid;
    if (d.h == INVALID_HANDLE_VALUE)
    {
        DWORD now = GetTickCount();
        if (now - g_hidScan < 2000) return false;
        g_hidScan = now;
        HidScan(d);
        if (d.h == INVALID_HANDLE_VALUE) return false;
    }
    for (int guard = 0; guard < 16; guard++)   // todos los informes que hayan llegado
    {
        if (!d.pending)
        {
            ResetEvent(d.ov.hEvent);
            DWORD got = 0;
            if (!ReadFile(d.h, d.buf.data(), d.repLen, &got, &d.ov))
            {
                if (GetLastError() != ERROR_IO_PENDING) { HidClose(d); return false; }
                d.pending = true;
            }
            else { ParseSony(d, d.buf.data(), got); continue; }
        }
        DWORD got = 0;
        if (!GetOverlappedResult(d.h, &d.ov, &got, FALSE))
        {
            if (GetLastError() == ERROR_IO_INCOMPLETE) break;
            HidClose(d); return false;
        }
        d.pending = false;
        ParseSony(d, d.buf.data(), got);
    }
    if (!d.st.present) return false;
    p = d.st;
    return true;
}

// XInput primero (lo que ya ve Windows como mando de Xbox); si no, el HID de Sony
static PadState ReadPad()
{
    static LONG visto = 0;
    std::string sel;
    { std::lock_guard<std::mutex> lk(g_selMx); sel = g_sel; }
    if (visto != g_selVer)   // (cambio de mando: se vuelve a buscar)
    {
        visto = g_selVer;
        HidClose(g_hid); g_hidScan = 0; g_xslot = -1; g_xlastScan = 0;
        g_xwant = sel.rfind("xi:", 0) == 0 ? atoi(sel.c_str() + 3) : -1;
        g_hidWant.clear();
        if (sel.rfind("hid:", 0) == 0) { std::wstring w; for (size_t i = 4; i < sel.size(); i++) w += (wchar_t)(unsigned char)sel[i]; g_hidWant = NormPath(w.c_str()); }
    }
    PadState p;
    if (sel == "ninguno") return p;
    if (sel.rfind("xi:", 0) == 0) return ReadXInput(p) ? p : PadState();
    if (sel.rfind("hid:", 0) == 0) return ReadHid(p) ? p : PadState();
    if (ReadXInput(p)) return p;
    if (ReadHid(p)) return p;
    return PadState();
}

// ------------------------------------------------------------------------------------------------ credenciales (DPAPI)
static std::wstring g_dir;
static std::wstring CredPath() { return g_dir + L"\\ps5.cred"; }

static std::wstring DefaultDir()
{
    wchar_t* p = nullptr; std::wstring r;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &p))) { r = p; CoTaskMemFree(p); }
    return r + L"\\ConsoleEnhancer\\puente";
}

static void MkDirs(const std::wstring& d)
{
    for (size_t i = 3; i < d.size(); i++) if (d[i] == L'\\') CreateDirectoryW(d.substr(0, i).c_str(), nullptr);
    CreateDirectoryW(d.c_str(), nullptr);
}

static const BYTE kEntropy[] = "ConsoleEnhancer.PuentePs5.v1";

static bool CredSave(const std::string& text)
{
    DATA_BLOB in = { (DWORD)text.size(), (BYTE*)text.data() }, ent = { (DWORD)sizeof(kEntropy) - 1, (BYTE*)kEntropy }, out = {};
    if (!CryptProtectData(&in, L"ConsoleEnhancer PS5", &ent, nullptr, nullptr, CRYPTPROTECT_UI_FORBIDDEN, &out)) return false;
    MkDirs(g_dir);
    std::wstring tmp = CredPath() + L".tmp";
    HANDLE f = CreateFileW(tmp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    bool ok = false;
    if (f != INVALID_HANDLE_VALUE) { DWORD w; ok = WriteFile(f, out.pbData, out.cbData, &w, nullptr) && w == out.cbData; CloseHandle(f); }
    LocalFree(out.pbData);
    if (ok) ok = MoveFileExW(tmp.c_str(), CredPath().c_str(), MOVEFILE_REPLACE_EXISTING) != 0;
    return ok;
}

static bool CredLoad(std::map<std::string, std::string>& kv)
{
    HANDLE f = CreateFileW(CredPath().c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return false;
    DWORD sz = GetFileSize(f, nullptr); std::vector<BYTE> raw(sz ? sz : 1); DWORD rd = 0;
    bool ok = sz > 0 && sz < (1u << 20) && ReadFile(f, raw.data(), sz, &rd, nullptr) && rd == sz;
    CloseHandle(f);
    if (!ok) return false;
    DATA_BLOB in = { sz, raw.data() }, ent = { (DWORD)sizeof(kEntropy) - 1, (BYTE*)kEntropy }, out = {};
    if (!CryptUnprotectData(&in, nullptr, &ent, nullptr, nullptr, CRYPTPROTECT_UI_FORBIDDEN, &out)) return false;
    std::string text((char*)out.pbData, out.cbData);
    SecureZeroMemory(out.pbData, out.cbData); LocalFree(out.pbData);
    size_t i = 0;
    while (i < text.size())
    {
        size_t e = text.find('\n', i); if (e == std::string::npos) e = text.size();
        std::string line = text.substr(i, e - i); i = e + 1;
        size_t q = line.find('=');
        if (q != std::string::npos) kv[line.substr(0, q)] = line.substr(q + 1);
    }
    return true;
}

static std::string Hex(const uint8_t* b, size_t n) { static const char* d = "0123456789abcdef"; std::string s; for (size_t i = 0; i < n; i++) { s += d[b[i] >> 4]; s += d[b[i] & 15]; } return s; }
static bool UnHex(const std::string& s, uint8_t* out, size_t n)
{
    if (s.size() != n * 2) return false;
    for (size_t i = 0; i < n; i++)
    {
        int v = 0;
        for (int k = 0; k < 2; k++) { char c = s[i * 2 + k]; int x = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1; if (x < 0) return false; v = v * 16 + x; }
        out[i] = (uint8_t)v;
    }
    return true;
}

static bool B64Decode(const std::string& s, uint8_t* out, size_t n)
{
    DWORD len = (DWORD)n;
    BYTE tmp[64];
    if (n > sizeof tmp) return false;
    DWORD got = sizeof tmp;
    if (!CryptStringToBinaryA(s.c_str(), (DWORD)s.size(), CRYPT_STRING_BASE64, tmp, &got, nullptr, nullptr)) return false;
    if (got != len) return false;
    memcpy(out, tmp, n);
    return true;
}

// ------------------------------------------------------------------------------------------------ chiaki
#ifdef CE_CON_CHIAKI
static ChiakiLog g_log;
static const uint32_t kLogBase = CHIAKI_LOG_ERROR | CHIAKI_LOG_WARNING | CHIAKI_LOG_INFO;

// puente\chiaki.log (junto a ps5.cred): lo que dice libchiaki -conexion, respuesta de la sesion, motivo de la PS5-, a ~200 KB se pasa a chiaki.log.old.
// Se REDACTAN las claves: lo que lleva key / nonce / token / morning / auth pierde el valor y toda cadena hex de 12+ o base64 de 20+ se oculta
static std::string Redacta(const char* msg)
{
    std::string s(msg), low = msg;
    for (size_t i = 0; i < low.size(); i++) low[i] = (char)tolower((unsigned char)low[i]);
    if (low.find("key") != std::string::npos || low.find("nonce") != std::string::npos || low.find("token") != std::string::npos ||
        low.find("morning") != std::string::npos || low.find("auth") != std::string::npos || low.find("secret") != std::string::npos)
    {
        size_t q = s.find_first_of(":=");
        if (q != std::string::npos) s = s.substr(0, q + 1) + " <oculto>";
    }
    auto isHex = [](char c) { return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'); };
    auto isB64 = [](char c) { return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '+' || c == '/' || c == '=' || c == '_' || c == '-'; };
    std::string o;
    for (size_t i = 0; i < s.size();)
    {
        size_t h = i; while (h < s.size() && isHex(s[h])) h++;
        size_t b = i; while (b < s.size() && isB64(s[b])) b++;
        if (h - i >= 12) { o += "<oculto>"; i = h; }
        else if (b - i >= 20) { o += "<oculto>"; i = b; }
        else { o += s[i]; i++; }
    }
    return o;
}

// (2.2.43, RPINTEGRADO) la imagen y el sonido de la PS5 (PuenteAv.cpp): con "ejecutar --video 1"
bool AvIniciar(); void AvReiniciar(); int AvImagenes(); void AvVideo(const uint8_t* d, size_t n); void AvAudioCab(int canales, int hz);
void AvAudio(const uint8_t* d, size_t n); void AvVolumen(int pct); void AvFin();
static bool g_video = false;
static void LogFile(const char* nivel, const std::string& msg);
void AvLog(const char* nivel, const std::string& msg) { LogFile(nivel, msg); }
static void LogFile(const char* nivel, const std::string& msg)
{
    std::wstring p = g_dir + L"\\chiaki.log";
    MkDirs(g_dir);
    WIN32_FILE_ATTRIBUTE_DATA fa;
    if (GetFileAttributesExW(p.c_str(), GetFileExInfoStandard, &fa) && fa.nFileSizeLow > 200 * 1024) MoveFileExW(p.c_str(), (p + L".old").c_str(), MOVEFILE_REPLACE_EXISTING);
    HANDLE f = CreateFileW(p.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    SYSTEMTIME t; GetLocalTime(&t);
    char head[64]; _snprintf_s(head, sizeof head, _TRUNCATE, "[%02d:%02d:%02d.%03d] %s ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, nivel);
    std::string line = std::string(head) + msg + "\r\n";
    DWORD w; WriteFile(f, line.data(), (DWORD)line.size(), &w, nullptr);
    CloseHandle(f);
}

static int g_httpCode = 0;        // codigo HTTP de la ultima respuesta de la sesion (se saca de la cabecera, que libchiaki solo da en el nivel verboso)
static unsigned g_rzn = 0;        // RP-Application-Reason de esa respuesta (libchiaki: "Reported Application Reason: 0x...")
static bool g_esperaCab = false;
static void LogCb(ChiakiLogLevel level, const char* msg, void*)
{
    if (level == CHIAKI_LOG_VERBOSE)
    {
        // Lo verboso no se escribe: solo se lee la primera fila del volcado de «Session Response Header:» para el codigo HTTP («HTTP/1.1 403 ...»)
        if (strstr(msg, "Session Response Header:")) { g_esperaCab = true; return; }
        if (!g_esperaCab || strncmp(msg, "offset", 6) == 0) return;
        g_esperaCab = false;
        const char* q = msg; while (*q == ' ') q++;
        while (isxdigit((unsigned char)*q)) q++;
        std::string row;
        for (int i = 0; i < 16; i++)
        {
            while (*q == ' ') q++;
            if (!isxdigit((unsigned char)q[0]) || !isxdigit((unsigned char)q[1])) break;
            char h[3] = { q[0], q[1], 0 }; row += (char)strtol(h, nullptr, 16); q += 2;
        }
        size_t sp = row.find(' ');
        int code = row.compare(0, 5, "HTTP/") == 0 && sp != std::string::npos ? atoi(row.c_str() + sp + 1) : 0;
        if (code > 0)
        {
            g_httpCode = code;
            char b[64]; _snprintf_s(b, sizeof b, _TRUNCATE, "Respuesta de la sesion: HTTP %d", code);
            LogFile("I", b); Say("log", "%s", b);
        }
        return;
    }
    if (level != CHIAKI_LOG_ERROR && level != CHIAKI_LOG_WARNING && level != CHIAKI_LOG_INFO) return;
    const char* rz = strstr(msg, "Reported Application Reason: ");
    if (rz) g_rzn = (unsigned)strtoul(rz + 29, nullptr, 16);
    std::string red = Redacta(msg);
    LogFile(level == CHIAKI_LOG_ERROR ? "E" : level == CHIAKI_LOG_WARNING ? "W" : "I", red);
    Say("log", "%s", red.c_str());
}

struct RegistCtx { HANDLE done; bool ok; ChiakiRegisteredHost host; };
static void RegistCb(ChiakiRegistEvent* ev, void* user)
{
    RegistCtx* c = (RegistCtx*)user;
    if (ev->type == CHIAKI_REGIST_EVENT_TYPE_FINISHED_SUCCESS && ev->registered_host) { c->ok = true; c->host = *ev->registered_host; }
    SetEvent(c->done);
}
#endif

static int CmdEmparejar(const std::string& host, const std::string& pin, const std::string& cuenta, bool ps4)
{
#ifndef CE_CON_CHIAKI
    (void)host; (void)pin; (void)cuenta; (void)ps4;
    Say("error", "sin-libchiaki Esta compilacion no lleva libchiaki (ver build_puente.bat)");
    return 3;
#else
    uint8_t acc[CHIAKI_PSN_ACCOUNT_ID_SIZE];
    if (!B64Decode(cuenta, acc, sizeof acc)) { Say("error", "cuenta-invalida El ID de cuenta de PSN debe ser base64 de 8 bytes"); return 2; }
    if (pin.size() != 8 || pin.find_first_not_of("0123456789") != std::string::npos) { Say("error", "pin-invalido El PIN son 8 cifras"); return 2; }
    if (host.empty()) { Say("error", "host-vacio Falta la direccion IP de la consola"); return 2; }
    chiaki_lib_init();
    chiaki_log_init(&g_log, kLogBase, LogCb, nullptr);
    ChiakiRegistInfo ri; memset(&ri, 0, sizeof ri);
    ri.target = ps4 ? CHIAKI_TARGET_PS4_10 : CHIAKI_TARGET_PS5_1;
    ri.host = host.c_str(); ri.broadcast = false; ri.psn_online_id = nullptr;
    memcpy(ri.psn_account_id, acc, sizeof acc);
    ri.pin = (uint32_t)strtoul(pin.c_str(), nullptr, 10);
    ri.holepunch_info = nullptr;
    RegistCtx ctx; ctx.done = CreateEventW(nullptr, TRUE, FALSE, nullptr); ctx.ok = false; memset(&ctx.host, 0, sizeof ctx.host);
    ChiakiRegist regist;
    Say("emparejando", "Enviando el PIN a la consola");
    if (chiaki_regist_start(&regist, &g_log, &ri, RegistCb, &ctx) != CHIAKI_ERR_SUCCESS) { Say("error", "regist No se pudo empezar el registro"); return 1; }
    DWORD w = WaitForSingleObject(ctx.done, 30000);
    if (w != WAIT_OBJECT_0) chiaki_regist_stop(&regist);
    chiaki_regist_fini(&regist);
    if (!ctx.ok) { Say("error", "regist-fallido PIN equivocado o caducado, IP incorrecta o la consola sin Remote Play activado"); return 1; }
    std::string t;
    t += "ps5=" + std::string(chiaki_target_is_ps5(ctx.host.target) ? "1" : "0") + "\n";
    t += "target=" + std::to_string((int)ctx.host.target) + "\n";
    t += "host=" + host + "\n";
    t += "regist_key=" + Hex((const uint8_t*)ctx.host.rp_regist_key, sizeof ctx.host.rp_regist_key) + "\n";
    t += "morning=" + Hex(ctx.host.rp_key, sizeof ctx.host.rp_key) + "\n";
    t += "mac=" + Hex(ctx.host.server_mac, 6) + "\n";
    t += "nick=" + std::string(ctx.host.server_nickname, strnlen(ctx.host.server_nickname, sizeof ctx.host.server_nickname)) + "\n";
    t += "cuenta=" + cuenta + "\n";
    bool ok = CredSave(t);
    SecureZeroMemory(&t[0], t.size()); SecureZeroMemory(&ctx.host, sizeof ctx.host);
    if (!ok) { Say("error", "guardar No se pudieron guardar las credenciales"); return 1; }
    Say("emparejado", "ok");
    return 0;
#endif
}

static int CmdEstado()
{
    std::map<std::string, std::string> kv;
    bool ok = CredLoad(kv);
    if (!ok)
    {
        DWORD a = GetFileAttributesW(CredPath().c_str());
        Say("estado", a == INVALID_FILE_ATTRIBUTES ? "sin-credenciales" : "credenciales-ilegibles");
        return 0;
    }
    // Solo datos que no son secretos: la consola (nombre, IP), el tipo y la cuenta emparejada (sin su ID entero)
    Say("estado", "emparejada nick=%s host=%s ps5=%s", kv["nick"].c_str(), kv["host"].c_str(), kv["ps5"].c_str());
    return 0;
}

static int CmdOlvidar()
{
    DeleteFileW(CredPath().c_str());
    Say("olvidado", "ok");
    return 0;
}

static int CmdPad()
{
    timeBeginPeriod(1);
    DWORD t0 = GetTickCount();
    float maxr = 0; bool any = false;
    while (GetTickCount() - t0 < 3000)
    {
        PadState p = ReadPad();
        if (p.present) { any = true; float r = (float)fabs(p.rx / 32767.0) + (float)fabs(p.ry / 32767.0); if (r > maxr) maxr = r; }
        Sleep(4);
    }
    Say("pad", any ? "visto fuente=%s stick-derecho-max=%.2f" : "no-visto", g_xslot >= 0 ? "xinput" : "hid", maxr);
    HidClose(g_hid);
    return any ? 0 : 1;
}

// ------------------------------------------------------------------------------------------------ ejecutar
static volatile LONG g_stop = 0;
static BOOL WINAPI CtrlHandler(DWORD) { InterlockedExchange(&g_stop, 1); return TRUE; }
// ---- quien tiene el mando: la app (silencio) o la PS5 ----
static volatile LONG g_silencio = 0, g_depura = 0;
static std::mutex g_fakeMx; static bool g_fakeOn = false; static PadState g_fake;   // (mando inventado, solo para pruebas: orden pad-falso)

struct Politica
{
    uint32_t holdBtn = 0; bool hL2 = false, hR2 = false, hLS = false, hRS = false;   // lo que estaba pulsado al salir del silencio: no cuenta hasta soltarse
    DWORD psAt = 0; bool psDown = false, psFwd = false;                              // la Guia / PS: solo mantenida 1,0 s va a la PS5
};

static double Mag(int x, int y) { return std::sqrt((double)x * x + (double)y * y); }

// El estado que SI se envia a la PS5 (y se publica al motor) a partir de lo que dice el mando
static PadState Efectivo(const PadState& raw, bool silencio, Politica& k)
{
    PadState e; e.present = raw.present;
    DWORD now = GetTickCount();
    if (silencio)
    {
        // neutro (botones soltados, sticks y gatillos a 0) y, a cada lectura, se apunta lo que esta pulsado: al salir, eso no cuenta hasta soltarse
        k.holdBtn = raw.buttons & ~B_PS; k.hL2 = raw.l2 > 30; k.hR2 = raw.r2 > 30;
        k.hLS = Mag(raw.lx, raw.ly) > 8000; k.hRS = Mag(raw.rx, raw.ry) > 8000;
        k.psDown = false; k.psFwd = false;
        return e;
    }
    k.holdBtn &= raw.buttons;
    if (k.hL2 && raw.l2 < 20) k.hL2 = false;
    if (k.hR2 && raw.r2 < 20) k.hR2 = false;
    if (k.hLS && Mag(raw.lx, raw.ly) < 6000) k.hLS = false;
    if (k.hRS && Mag(raw.rx, raw.ry) < 6000) k.hRS = false;
    e.buttons = raw.buttons & ~(B_PS | k.holdBtn);
    e.l2 = k.hL2 ? 0 : raw.l2; e.r2 = k.hR2 ? 0 : raw.r2;
    if (!k.hLS) { e.lx = raw.lx; e.ly = raw.ly; }
    if (!k.hRS) { e.rx = raw.rx; e.ry = raw.ry; }
    bool ps = (raw.buttons & B_PS) != 0;
    e.full = raw.full; e.gx = raw.gx; e.gy = raw.gy; e.gz = raw.gz; e.ax = raw.ax; e.ay = raw.ay; e.az = raw.az; e.ts = raw.ts; e.t[0] = raw.t[0]; e.t[1] = raw.t[1];
    if (raw.ds) { if (ps) e.buttons |= B_PS; return e; }   // (1.3.13) DualSense: PS va entero a la PS5; el menu de la app es el boton del micro
    if (ps && !k.psDown) { k.psDown = true; k.psAt = now; k.psFwd = false; }
    else if (!ps) { k.psDown = false; k.psFwd = false; }
    if (k.psDown && !k.psFwd && now - k.psAt >= 1000) k.psFwd = true;
    if (k.psFwd) e.buttons |= B_PS;
    return e;
}

// (1.3.7) la pausa entre lecturas del mando, en ms: 4 = 250 Hz; con "hz N" desde el lanzador, 1000 / N (1000 Hz = 1 ms; timeBeginPeriod(1) ya esta puesto)
static volatile LONG g_pausaMs = 1;
// (1.3.13) sensibilidad del panel tactil en Remote Play, en % (orden "tactil N"): lo que se mueve cada dedo desde donde se poso
static volatile LONG g_tactilPct = 100;
// (29-11, "el panel tactil por Remote Play es muy sensible") orden "tactil-filtro 1|0" (ini ps5_tactil_filtro; 0 = como antes): zona muerta
// alrededor de donde se posa el dedo (el temblor del pulgar quieto ya no desliza), suavizado corto del movimiento, roces de menos de
// TACTIL_ROCE_MS sin moverse que no llegan a la PS5 y el clic del panel con un minimo de 25 ms pulsado (rebotes y roces fuertes); ToChiaki
static volatile LONG g_tactilFiltro = 1;
static volatile LONG g_despierta = 0;   // (orden "despierta")

static DWORD WINAPI StdinThread(LPVOID)
{
    char l[256];
    while (fgets(l, sizeof l, stdin))
    {
        if (strstr(l, "salir")) break;   // (strstr: un BOM delante no lo estropea)
        const char* s = strstr(l, "silencio");
        if (s) { InterlockedExchange(&g_silencio, atoi(s + 8) != 0 ? 1 : 0); continue; }
        const char* hz = strstr(l, "hz ");
        if (hz && hz == l) { int n = atoi(hz + 3); if (n < 125) n = 125; if (n > 1000) n = 1000; InterlockedExchange(&g_pausaMs, (LONG)(1000 / n < 1 ? 1 : 1000 / n)); continue; }
        const char* lz = strstr(l, "luz ");
        if (lz && lz - l <= 3)
        {
            int a = 0, b = 0, c = 0, d = 100; std::lock_guard<std::mutex> lk(g_sal.mx);
            if (strncmp(lz + 4, "ps5", 3) == 0) { g_sal.colorPs5 = true; sscanf_s(lz + 7, "%d", &d); }
            else if (sscanf_s(lz + 4, "%d %d %d %d", &a, &b, &c, &d) >= 3) { g_sal.colorPs5 = false; g_sal.fijo[0] = (uint8_t)a; g_sal.fijo[1] = (uint8_t)b; g_sal.fijo[2] = (uint8_t)c; }
            g_sal.brillo = d < 0 ? 0 : d > 100 ? 100 : d; g_sal.cambio = true; continue;
        }
        if (strstr(l, "despierta")) { InterlockedExchange(&g_despierta, 1); continue; }
        const char* vo = strstr(l, "volumen ");
        if (vo && vo - l <= 3) { AvVolumen(atoi(vo + 8)); continue; }   // (2.2.43: el volumen del sonido de Remote Play, 0-100)
        const char* am = strstr(l, "apagar-mando");
        if (am) { ApagaMando("la consola se ha apagado", strstr(l, "prueba") != nullptr); continue; }
        const char* tf = strstr(l, "tactil-filtro ");
        if (tf && tf - l <= 3) { int n = atoi(tf + 14) != 0 ? 1 : 0; InterlockedExchange(&g_tactilFiltro, n); Say("tactil-filtro", "%d", n); continue; }   // (29-11)
        const char* tc = strstr(l, "tactil ");
        if (tc && tc - l <= 3) { int n = atoi(tc + 7); n = n < 10 ? 10 : n > 100 ? 100 : n; InterlockedExchange(&g_tactilPct, n); Say("tactil", "%d", n); continue; }   // (1.3.13: acuse, al registro de la app)
        const char* m = strstr(l, "mando ");
        if (m)
        {
            std::string v = m + 6; while (!v.empty() && (v.back() == '\n' || v.back() == '\r' || v.back() == ' ')) v.pop_back();
            { std::lock_guard<std::mutex> lk(g_selMx); g_sel = v.empty() ? "-" : v; }
            InterlockedIncrement(&g_selVer);
            continue;
        }
        const char* lp = strstr(l, "luz-prueba ");   // (pruebas: color de la barra de luz, para ver que el mando admite lo que se le manda)
        if (lp)
        {
            int rr = 0, gg = 0, bb = 0; sscanf_s(lp + 11, "%d %d %d", &rr, &gg, &bb);
            std::lock_guard<std::mutex> lk(g_sal.mx); g_sal.rgb[0] = (uint8_t)rr; g_sal.rgb[1] = (uint8_t)gg; g_sal.rgb[2] = (uint8_t)bb; g_sal.colorPs5 = false; memcpy(g_sal.fijo, g_sal.rgb, 3); g_sal.cambio = true; continue;
        }
        const char* f = strstr(l, "pad-falso");
        if (f)
        {
            std::lock_guard<std::mutex> lk(g_fakeMx);
            unsigned b = 0; int lx = 0, ly = 0, rx = 0, ry = 0, l2 = 0, r2 = 0;
            if (strstr(f, "off")) g_fakeOn = false;
            else if (sscanf_s(f + 9, "%x %d %d %d %d %d %d", &b, &lx, &ly, &rx, &ry, &l2, &r2) >= 1)
            {
                g_fake = PadState(); g_fake.buttons = b; g_fake.lx = (int16_t)lx; g_fake.ly = (int16_t)ly; g_fake.rx = (int16_t)rx; g_fake.ry = (int16_t)ry;
                g_fake.l2 = (uint8_t)l2; g_fake.r2 = (uint8_t)r2; g_fake.present = true; g_fakeOn = true;
            }
        }
    }
    InterlockedExchange(&g_stop, 1);   // (tambien al cerrarse la entrada: el lanzador ha muerto)
    return 0;
}

#ifdef CE_CON_CHIAKI
// (1.3.13) las vibraciones finas del DualSense llegan como sonido (3000 Hz, dos canales de 16 bits): su fuerza media mueve los motores
static void HapticHeader(ChiakiAudioHeader*, void*) { }
static void SinSonido(uint8_t*, size_t, void*) { }   // (el sonido del juego ya llega por la capturadora)
static void HapticFrame(uint8_t* buf, size_t n, void*)
{
    size_t m = n / 4; if (m == 0) return;
    long long i = 0, d = 0;
    for (size_t k = 0; k < m; k++) { i += abs((int)(int16_t)(buf[4 * k] | (buf[4 * k + 1] << 8))); d += abs((int)(int16_t)(buf[4 * k + 2] | (buf[4 * k + 3] << 8))); }
    auto fuerza = [m](long long suma) { long long v = suma / (long long)m * 255 / 8192; return (uint8_t)(v > 255 ? 255 : v < 3 ? 0 : v); };
    std::lock_guard<std::mutex> lk(g_sal.mx);
    g_sal.hapI = fuerza(i); g_sal.hapD = fuerza(d); g_sal.hapAt = GetTickCount(); if (g_sal.hapI || g_sal.hapD) g_sal.vibra = true;
}
struct SessionCtx { std::atomic<int> state{ 0 }; /* 0 no, 1 conectando, 2 conectado, 3 caida, 4 fatal */ std::string why; bool sessReq = false; int sessFails = 0; bool apagando = false; };
// (1.3.13) ¿como esta la consola? SRCH por UDP (descubrimiento de chiaki): 200 encendida, 620 en reposo, 0 sin respuesta. A una consola en
// reposo NO se le abre sesion: abrirla la enciende (al ponerla en reposo se volvia a encender sola)
static int EstadoConsola(const std::string& host, bool ps5)
{
    static bool wsa = false; if (!wsa) { WSADATA w; wsa = WSAStartup(MAKEWORD(2, 2), &w) == 0; }
    sockaddr_in a; memset(&a, 0, sizeof a); a.sin_family = AF_INET; a.sin_port = htons(ps5 ? 9302 : 987);
    if (inet_pton(AF_INET, host.c_str(), &a.sin_addr) != 1) return 0;
    SOCKET s = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP); if (s == INVALID_SOCKET) return 0;
    char q[96]; _snprintf_s(q, sizeof q, _TRUNCATE, "SRCH * HTTP/1.1\ndevice-discovery-protocol-version:%s\n", ps5 ? "00030010" : "00020020");
    DWORD espera = 350; setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, (const char*)&espera, sizeof espera);
    int r = 0;
    for (int i = 0; i < 2 && r == 0; i++)
    {
        sendto(s, q, (int)strlen(q) + 1, 0, (sockaddr*)&a, sizeof a);
        char b[512]; sockaddr_in de; int dn = sizeof de;
        int n = recvfrom(s, b, sizeof b - 1, 0, (sockaddr*)&de, &dn);
        if (n > 12 && de.sin_addr.s_addr == a.sin_addr.s_addr) { b[n] = 0; if (strncmp(b, "HTTP/1.1 ", 9) == 0) r = atoi(b + 9); }
    }
    closesocket(s);
    return r;
}
static void EventCb(ChiakiEvent* ev, void* user)
{
    SessionCtx* c = (SessionCtx*)user;
    switch (ev->type)
    {
        case CHIAKI_EVENT_CONNECTED: c->state = 2; Say("conectado", "Sesion de Remote Play abierta (solo mando, sin video ni audio)"); break;
        case CHIAKI_EVENT_LOGIN_PIN_REQUEST: c->why = "La consola pide el PIN de inicio de sesion (no soportado aqui)"; c->state = 4; break;
        case CHIAKI_EVENT_QUIT:
        {
            bool fatal = ev->quit.reason == CHIAKI_QUIT_REASON_SESSION_REQUEST_RP_VERSION_MISMATCH || ev->quit.reason == CHIAKI_QUIT_REASON_SESSION_REQUEST_CONNECTION_REFUSED
                         || ev->quit.reason == CHIAKI_QUIT_REASON_PSN_REGIST_FAILED;
            // con el codigo HTTP y el motivo de la PS5 (RP-Application-Reason) que hayan salido, para que el lanzador lo traduzca
            char wb[256]; _snprintf_s(wb, sizeof wb, _TRUNCATE, "%s [http=%d razon=0x%08x]", chiaki_quit_reason_string(ev->quit.reason), g_httpCode, g_rzn);
            c->why = wb;
            ChiakiQuitReason qr = ev->quit.reason;
            c->apagando = qr == CHIAKI_QUIT_REASON_STREAM_CONNECTION_REMOTE_SHUTDOWN;
            c->sessReq = qr == CHIAKI_QUIT_REASON_SESSION_REQUEST_UNKNOWN || qr == CHIAKI_QUIT_REASON_SESSION_REQUEST_CONNECTION_REFUSED || qr == CHIAKI_QUIT_REASON_SESSION_REQUEST_RP_IN_USE ||
                         qr == CHIAKI_QUIT_REASON_SESSION_REQUEST_RP_CRASH || qr == CHIAKI_QUIT_REASON_SESSION_REQUEST_RP_VERSION_MISMATCH;
            c->state = fatal ? 4 : 3;
            break;
        }
        case CHIAKI_EVENT_RUMBLE: { std::lock_guard<std::mutex> lk(g_sal.mx); g_sal.motorI = ev->rumble.left; g_sal.motorD = ev->rumble.right; g_sal.vibra = true; g_sal.cambio = true; break; }
        case CHIAKI_EVENT_TRIGGER_EFFECTS:
        {
            std::lock_guard<std::mutex> lk(g_sal.mx);
            g_sal.gatI[0] = ev->trigger_effects.type_left; memcpy(g_sal.gatI + 1, ev->trigger_effects.left, 10);
            g_sal.gatD[0] = ev->trigger_effects.type_right; memcpy(g_sal.gatD + 1, ev->trigger_effects.right, 10);
            g_sal.gatillos = true; g_sal.cambio = true; break;
        }
        case CHIAKI_EVENT_LED_COLOR: { std::lock_guard<std::mutex> lk(g_sal.mx); memcpy(g_sal.rgb, ev->led_state, 3); g_sal.luz = true; g_sal.cambio = true; break; }
        case CHIAKI_EVENT_PLAYER_INDEX:
        {
            static const uint8_t leds[4] = { 0x04, 0x0A, 0x15, 0x1B };
            std::lock_guard<std::mutex> lk(g_sal.mx); g_sal.jugador = leds[ev->player_index & 3]; g_sal.hayJugador = true; g_sal.cambio = true; break;
        }
        default: break;
    }
}
static bool VideoCb(uint8_t* buf, size_t n, int32_t, bool, void*) { if (g_video) AvVideo(buf, n); return true; }   // (2.2.43: con --video 1, a PuenteAv.cpp)
static void SonidoCab(ChiakiAudioHeader* h, void*) { if (g_video && h) AvAudioCab(h->channels, (int)h->rate); }
static void SonidoFrame(uint8_t* buf, size_t n, void*) { if (g_video) AvAudio(buf, n); }   // (con el video desactivado no llega; por si acaso, descartado sin decodificar)
#endif

#ifdef CE_CON_CHIAKI
static void ToChiaki(const PadState& p, bool up, ChiakiControllerState* out);
#endif

static int CmdEjecutar(const std::string& hostArg, DWORD padre, bool sinConsola)
{
    timeBeginPeriod(1);
    SetConsoleCtrlHandler(CtrlHandler, TRUE);
    if (!ShmOpen()) { Say("error", "memoria No se pudo crear la memoria compartida"); return 1; }
    if (g_video && !AvIniciar()) { Say("error", "video No se pudo preparar la imagen y el sonido"); g_video = false; }
    HANDLE hPadre = padre ? OpenProcess(SYNCHRONIZE, FALSE, padre) : nullptr;
    CreateThread(nullptr, 0, StdinThread, nullptr, 0, nullptr);
    Say("arrancado", "pid=%lu", GetCurrentProcessId());

#ifdef CE_CON_CHIAKI
    ChiakiSession session; SessionCtx ctx; bool sessionUp = false, loweredLog = false; DWORD nextTry = 0;
    bool modoDs = false, reposo = false, contesta = false; DWORD apagadaEn = 0; int falloDs = 0; DWORD conectoDesde = 0, arranque = 0;
    std::map<std::string, std::string> kv; std::string host = hostArg;
    ChiakiConnectInfo ci; memset(&ci, 0, sizeof ci);
    bool haveCred = false;
    if (!sinConsola)
    {
        haveCred = CredLoad(kv);
        if (!haveCred) { Say("error", "sin-credenciales Hay que emparejar primero con la PS5"); sinConsola = true; }
        else if (host.empty()) host = kv["host"];
    }
    if (!sinConsola)
    {
        chiaki_lib_init();
        chiaki_log_init(&g_log, kLogBase, LogCb, nullptr);
    }
#else
    if (!sinConsola) { Say("error", "sin-libchiaki Esta compilacion no lleva libchiaki: solo se lee el mando (--sin-consola)"); sinConsola = true; }
    (void)hostArg;
#endif

#ifdef CE_CON_CHIAKI
    ChiakiControllerState sent; chiaki_controller_state_set_idle(&sent);
#endif
    DWORD lastSend = 0; bool padSeen = false; DWORD lastPadLog = 0;
    std::thread salida(SalidaHilo);
    Politica pol; PadState ultDepura; bool ultSil = false, depuraInit = false;
    while (!g_stop)
    {
        if (hPadre && WaitForSingleObject(hPadre, 0) == WAIT_OBJECT_0) break;
        PadState raw = ReadPad();
        { std::lock_guard<std::mutex> lk(g_fakeMx); if (g_fakeOn) raw = g_fake; }
        bool sil = g_silencio != 0;
        { std::lock_guard<std::mutex> lk(g_sal.mx); if (g_sal.callado != sil) { g_sal.callado = sil; g_sal.cambio = true; } }
        PadState p = Efectivo(raw, sil, pol);   // (lo que va a la PS5 y al motor: neutro con silencio; ver arriba)
        if (p.present != padSeen) { padSeen = p.present; Say(padSeen ? "mando" : "sin-mando", padSeen ? "visto" : "no-visto"); }
        if (g_depura && (!depuraInit || sil != ultSil || p.buttons != ultDepura.buttons || p.l2 != ultDepura.l2 || p.r2 != ultDepura.r2 ||
                         (p.lx == 0) != (ultDepura.lx == 0) || (p.ly == 0) != (ultDepura.ly == 0) || (p.rx == 0) != (ultDepura.rx == 0) || (p.ry == 0) != (ultDepura.ry == 0)))
        {
            depuraInit = true; ultDepura = p; ultSil = sil;
            Say("enviado", "silencio=%d botones=%x l2=%d r2=%d ls=%d,%d rs=%d,%d", sil ? 1 : 0, (unsigned)p.buttons, p.l2, p.r2, p.lx, p.ly, p.rx, p.ry);
            if (p.full) Say("movimiento", "g=%.1f,%.1f,%.1f a=%.2f,%.2f,%.2f tacto=%d:%d,%d", (p.gx - g_gCero[0]) * g_gEsc[0], (p.gy - g_gCero[1]) * g_gEsc[1], (p.gz - g_gCero[2]) * g_gEsc[2],
                (p.ax - g_aCero[0]) * g_aEsc[0], (p.ay - g_aCero[1]) * g_aEsc[1], (p.az - g_aCero[2]) * g_aEsc[2], p.t[0].on, p.t[0].x, p.t[0].y);
        }
        uint32_t flags = 1u | (p.present ? 2u : 0u);
#ifdef CE_CON_CHIAKI
        if (!sinConsola)
        {
            DWORD now = GetTickCount();
            if (arranque == 0) arranque = now;
            // (la primera sesion espera a saber que mando es: la orden del lanzador y la primera lectura tardan un momento)
            bool toca = !sessionUp && (int)(now - nextTry) >= 0 && (now - arranque > 2500 || (raw.present && now - arranque > 600));
            if (InterlockedExchange(&g_despierta, 0)) { apagadaEn = 0; nextTry = now; }   // (el lanzador acaba de mandar la orden de encendido)
            if (toca)
            {
                // (1.3.13, "que tarde menos en encender") se pregunta cada segundo y solo se abre sesion cuando dice que esta encendida: asi se
                // conecta al momento. Una consola que contesta y ahora calla esta arrancando o apagandose: se espera sin gastar intentos
                int est = EstadoConsola(host, kv["ps5"] == "1");
                if (est != 0) contesta = true;
                if (apagadaEn != 0 && (est != 200 || now - apagadaEn > 40000)) apagadaEn = 0;   // (ya se la vio apagarse)
                if (est == 620 || (est != 200 && contesta) || apagadaEn != 0)
                {
                    if (!reposo) { reposo = true; LogFile("I", "La consola esta en reposo, apagandose o arrancando: no se le abre sesion (una sesion la encenderia); se conecta en cuanto este encendida"); Say("conectando", "reposo La consola esta en reposo"); }
                    ctx.sessFails = 0; nextTry = now + 1000; toca = false;
                }
            }
            if (toca)
            {
                reposo = false;
                memset(&ci, 0, sizeof ci);
                ci.ps5 = kv["ps5"] == "1";
                static std::string h; h = host; ci.host = h.c_str();
                std::string rk = kv["regist_key"], mo = kv["morning"];
                if (!UnHex(rk, (uint8_t*)ci.regist_key, sizeof ci.regist_key) || !UnHex(mo, ci.morning, sizeof ci.morning)) { Say("error", "credenciales Credenciales danadas: hay que emparejar otra vez"); break; }
                size_t rkl = 0; while (rkl < sizeof ci.regist_key && ci.regist_key[rkl]) rkl++;   // (libchiaki manda la clave hasta el primer 0)
                if (rkl == 0) { Say("error", "credenciales La clave de registro esta vacia: hay que emparejar otra vez"); break; }
                { char lb[200]; _snprintf_s(lb, sizeof lb, _TRUNCATE, "Conectando: host=%s ps5=%d clave_registro=%u bytes (hasta el primer 0) rp_key=16 bytes", host.c_str(), ci.ps5 ? 1 : 0, (unsigned)rkl); LogFile("I", lb); }
                chiaki_connect_video_profile_preset(&ci.video_profile, CHIAKI_VIDEO_RESOLUTION_PRESET_360p, CHIAKI_VIDEO_FPS_PRESET_30);
                ci.video_profile_auto_downgrade = true; ci.enable_keyboard = false; ci.enable_dualsense = false;
                ci.audio_video_disabled = CHIAKI_AUDIO_VIDEO_DISABLED;   // SIN video ni audio: solo la entrada
                if (g_video)   // (2.2.43, RPINTEGRADO) con la imagen y el sonido: 1080p / 60 en H.264 (el decodificador de Windows lo hace sin extensiones)
                {
                    chiaki_connect_video_profile_preset(&ci.video_profile, CHIAKI_VIDEO_RESOLUTION_PRESET_1080p, CHIAKI_VIDEO_FPS_PRESET_60);
                    ci.video_profile.codec = CHIAKI_CODEC_H264;
                    ci.audio_video_disabled = CHIAKI_NONE_DISABLED;
                    AvReiniciar();
                }
                // (1.3.13) con un DualSense, sesion de DualSense (gatillos y vibraciones finas: estas van por el canal de sonido, que no se
                // reproduce). Si la PS5 la rechaza dos veces seguidas, como antes el resto de la ejecucion
                modoDs = raw.ds && falloDs < 2;
                if (modoDs) { ci.enable_dualsense = true; ci.audio_video_disabled = g_video ? CHIAKI_NONE_DISABLED : CHIAKI_VIDEO_DISABLED; }
                conectoDesde = 0;
                ci.auto_regist = false; ci.packet_loss_max = 0.05; ci.enable_idr_on_fec_failure = g_video;   // (2.2.43: con video, una imagen completa si se pierde una)
                loweredLog = false; ctx.state = 1; ctx.why.clear(); ctx.sessReq = false; ctx.apagando = false;
                g_httpCode = 0; g_rzn = 0; g_esperaCab = false;
                chiaki_log_set_level(&g_log, CHIAKI_LOG_ALL & ~CHIAKI_LOG_DEBUG);   // (verboso solo al pedir la sesion: de ahi sale el codigo HTTP)
                if (chiaki_session_init(&session, &ci, &g_log) == CHIAKI_ERR_SUCCESS)
                {
                    chiaki_session_set_event_cb(&session, EventCb, &ctx);
                    chiaki_session_set_video_sample_cb(&session, VideoCb, nullptr);
                    if (modoDs) { ChiakiAudioSink hs; hs.user = nullptr; hs.header_cb = HapticHeader; hs.frame_cb = HapticFrame; chiaki_session_set_haptics_sink(&session, &hs);
                        ChiakiAudioSink as; as.user = nullptr; as.header_cb = HapticHeader; as.frame_cb = SinSonido; chiaki_session_set_audio_sink(&session, &as); }
                    if (g_video) { ChiakiAudioSink so; so.user = nullptr; so.header_cb = SonidoCab; so.frame_cb = SonidoFrame; chiaki_session_set_audio_sink(&session, &so); }   // (2.2.43: el sonido del juego)
                    LogFile("I", modoDs ? "Sesion de DualSense (vibracion, gatillos, movimiento, panel tactil)" : "Sesion de solo mando basico");
                    if (chiaki_session_start(&session) == CHIAKI_ERR_SUCCESS) { sessionUp = true; Say("conectando", "host=%s", host.c_str()); }
                    else { chiaki_session_fini(&session); ctx.state = 3; ctx.why = "no se pudo iniciar la sesion"; }
                }
                else { ctx.state = 3; ctx.why = "no se pudo crear la sesion"; }
                nextTry = now + 5000;
            }
            if (sessionUp && ctx.state == 2 && conectoDesde == 0) conectoDesde = now;
            if (sessionUp && ctx.state >= 3)
            {
                if (modoDs) { if (conectoDesde != 0 && now - conectoDesde > 15000) falloDs = 0; else if (!ctx.sessReq && ++falloDs >= 2) { LogFile("E", "La sesion de DualSense falla: se sigue con la basica"); ctx.sessFails = 0; } }
                chiaki_log_set_level(&g_log, kLogBase);
                chiaki_session_stop(&session); chiaki_session_join(&session); chiaki_session_fini(&session);
                sessionUp = false;
                if (ctx.sessReq) ctx.sessFails++; else ctx.sessFails = 0;
                std::string pref = ctx.sessReq ? "sesion " : "";
                LogFile("E", "Sesion terminada: " + ctx.why);
                if (ctx.apagando && conectoDesde != 0) ApagaMando("la consola se apaga o entra en reposo", false);
                if (ctx.sessReq && ctx.sessFails >= (contesta ? 15 : 3) && ctx.state != 4)   // la PS5 rechaza la peticion de sesion una y otra vez: no se reintenta eternamente
                {
                    Say("error", "sesion-detenido %s", ctx.why.c_str());
                    break;
                }
                Say(ctx.state == 4 ? "error" : "caida", "%s%s", pref.c_str(), ctx.why.c_str());
                if (ctx.state == 4) break;   // fatal: no reintentar (version, credenciales...)
                if (ctx.apagando) apagadaEn = now;   // (la consola apagandose aun contesta "encendida" un rato)
                ctx.state = 0; nextTry = now + (contesta ? 1500 : 5000);
            }
            if (sessionUp && ctx.state == 2)
            {
                if (!loweredLog) { chiaki_log_set_level(&g_log, kLogBase); loweredLog = true; ctx.sessFails = 0; }
                flags |= 4u;
                ChiakiControllerState cs; ToChiaki(p, true, &cs);
                if (!chiaki_controller_state_equals(&cs, &sent) || now - lastSend > 100) { chiaki_session_set_controller_state(&session, &cs); sent = cs; lastSend = now; }
            }
        }
#endif
        if (p.present)
        {
            flags |= 8u;
            ShmWrite(p.rx / 32767.0f, -p.ry / 32767.0f, p.lx / 32767.0f, -p.ly / 32767.0f, p.buttons, flags);   // (el stick para el motor: arriba positivo)
        }
        else ShmWrite(0, 0, 0, 0, 0, flags);
        Sleep((DWORD)g_pausaMs);
    }

#ifdef CE_CON_CHIAKI
    if (sessionUp) { chiaki_session_stop(&session); chiaki_session_join(&session); chiaki_session_fini(&session); }
    SecureZeroMemory(&ci, sizeof ci);
    for (auto& e : kv) SecureZeroMemory(&e.second[0], e.second.size());
#endif
    g_salFin = true; salida.join();   // (el mando se queda sin vibracion ni gatillos duros)
    ShmWrite(0, 0, 0, 0, 0, 0);
    HidClose(g_hid);
    if (g_video) AvFin();
    Say("parado", "ok");
    return 0;
}

#ifdef CE_CON_CHIAKI
static void ToChiaki(const PadState& p, bool, ChiakiControllerState* out)
{
    chiaki_controller_state_set_idle(out);
    out->buttons = p.buttons; out->l2_state = p.l2; out->r2_state = p.r2;
    if (p.l2 > 0) out->buttons |= CHIAKI_CONTROLLER_ANALOG_BUTTON_L2;
    if (p.r2 > 0) out->buttons |= CHIAKI_CONTROLLER_ANALOG_BUTTON_R2;
    out->left_x = p.lx; out->left_y = p.ly; out->right_x = p.rx; out->right_y = p.ry;
    // (29-11) el clic del panel con el filtro del panel tactil: solo tras 25 ms seguidos pulsado (rebotes y roces fuertes; se suelta al momento)
    static DWORD clicEn = 0;
    if (p.buttons & B_TOUCH) { DWORD a = GetTickCount(); if (clicEn == 0) clicEn = a ? a : 1; if (g_tactilFiltro != 0 && a - clicEn < 25) out->buttons &= ~(uint32_t)CHIAKI_CONTROLLER_BUTTON_TOUCHPAD; }
    else clicEn = 0;
    // (1.3.13, "la sensibilidad del panel tactil no tiene efecto") sin los informes completos del DualSense (0x31 por Bluetooth) no hay dedos:
    // a la PS5 solo le llega el clic y la sensibilidad no puede hacer nada. Se dice una vez en chiaki.log, y el primer dedo con la que va
    static DWORD sinCompletoDesde = 0; static bool dichoSin = false, dichoDedo = false;
    if (!p.full)
    {
        DWORD ahora = GetTickCount();
        if (sinCompletoDesde == 0) sinCompletoDesde = ahora;
        if (!dichoSin && ahora - sinCompletoDesde > 5000) { dichoSin = true; LogFile("E", "El mando no manda los informes completos (movimiento y panel tactil): a la PS5 solo le llegan los botones y el clic del panel"); }
        return;
    }
    sinCompletoDesde = 0;
    static int dedo[2] = { -1, -1 }; static float x0[2], y0[2];
    float k = g_tactilPct / 100.0f;
    bool filtro = g_tactilFiltro != 0;
    if (!dichoDedo && (p.t[0].on || p.t[1].on)) { dichoDedo = true; char lb[128]; _snprintf_s(lb, sizeof lb, _TRUNCATE, "Panel tactil: primer dedo a la PS5 (sensibilidad %d %%, filtro %d)", (int)g_tactilPct, filtro ? 1 : 0); LogFile("I", lb); }
    // (29-11) con el filtro: el dedo no llega a la PS5 hasta que lleva TACTIL_ROCE_MS posado o se ha movido fuera de la zona muerta; el
    // movimiento es el que pasa de la zona muerta (sin salto al salir), por la sensibilidad y suavizado (constante de TACTIL_SUAVE_MS)
    const float TACTIL_ZONA = 40.0f, TACTIL_SUAVE_MS = 12.0f; const DWORD TACTIL_ROCE_MS = 45;
    static DWORD posadoEn[2] = { 0, 0 }; static bool vale[2] = { false, false }; static float sx[2], sy[2]; static LARGE_INTEGER antesQ = { 0 }, frecQ = { 0 };
    LARGE_INTEGER q; QueryPerformanceCounter(&q); if (frecQ.QuadPart == 0) QueryPerformanceFrequency(&frecQ);
    float dtMs = antesQ.QuadPart ? (float)((q.QuadPart - antesQ.QuadPart) * 1000.0 / frecQ.QuadPart) : 1.0f; antesQ = q;
    if (dtMs > 100.0f) dtMs = 100.0f;
    float alfa = 1.0f - expf(-dtMs / TACTIL_SUAVE_MS);
    DWORD ahoraT = GetTickCount();
    for (int i = 0; i < 2; i++)
    {
        out->touches[i].id = p.t[i].on ? (int8_t)p.t[i].id : (int8_t)-1;
        int x = p.t[i].x > 1919 ? 1919 : p.t[i].x, y = p.t[i].y > 1079 ? 1079 : p.t[i].y;
        if (!p.t[i].on) { dedo[i] = -1; vale[i] = false; }
        else if (!filtro)
        {
            if (dedo[i] != (int)p.t[i].id) { dedo[i] = p.t[i].id; x0[i] = (float)x; y0[i] = (float)y; }
            x = (int)(x0[i] + (x - x0[i]) * k + 0.5f); y = (int)(y0[i] + (y - y0[i]) * k + 0.5f);   // (se posa donde de verdad; se desliza menos)
        }
        else
        {
            if (dedo[i] != (int)p.t[i].id) { dedo[i] = p.t[i].id; x0[i] = (float)x; y0[i] = (float)y; sx[i] = (float)x; sy[i] = (float)y; posadoEn[i] = ahoraT; vale[i] = false; }
            sx[i] += ((float)x - sx[i]) * alfa; sy[i] += ((float)y - sy[i]) * alfa;   // (suavizado del dedo: el ruido del sensor y el temblor)
            float dx = sx[i] - x0[i], dy = sy[i] - y0[i], d = sqrtf(dx * dx + dy * dy);
            if (!vale[i] && (ahoraT - posadoEn[i] >= TACTIL_ROCE_MS || d > TACTIL_ZONA)) vale[i] = true;
            float f = d > TACTIL_ZONA ? (d - TACTIL_ZONA) / d * k : 0.0f;   // (zona muerta radial: al salir de ella el movimiento empieza en 0)
            x = (int)(x0[i] + dx * f + 0.5f); y = (int)(y0[i] + dy * f + 0.5f);
            x = x < 0 ? 0 : x > 1919 ? 1919 : x; y = y < 0 ? 0 : y > 1079 ? 1079 : y;
            if (!vale[i]) out->touches[i].id = -1;   // (un roce: aun no)
        }
        out->touches[i].x = (uint16_t)x; out->touches[i].y = (uint16_t)y;
    }
    static ChiakiOrientationTracker orient; static ChiakiAccelNewZero cero; static bool hecho = false; static uint32_t antes = 0; static uint64_t us = 0;
    if (!hecho) { chiaki_orientation_tracker_init(&orient); chiaki_accel_new_zero_set_inactive(&cero, false); hecho = true; antes = p.ts; }
    if (p.ts != antes)
    {
        us += (uint32_t)(p.ts - antes) / 3; antes = p.ts;   // (el reloj del mando va a 3 MHz)
        const float rad = 3.14159265f / 180.0f;
        chiaki_orientation_tracker_update(&orient, (p.gx - g_gCero[0]) * g_gEsc[0] * rad, (p.gy - g_gCero[1]) * g_gEsc[1] * rad, (p.gz - g_gCero[2]) * g_gEsc[2] * rad,
            (p.ax - g_aCero[0]) * g_aEsc[0], (p.ay - g_aCero[1]) * g_aEsc[1], (p.az - g_aCero[2]) * g_aEsc[2], &cero, false, (uint32_t)us);
    }
    chiaki_orientation_tracker_apply_to_controller_state(&orient, out);
}
#endif

// ------------------------------------------------------------------------------------------------ main
int wmain(int argc, wchar_t** argv)
{
    SetConsoleOutputCP(CP_UTF8);
    std::map<std::string, std::string> opt; std::string cmd;
    auto narrow = [](const wchar_t* w) { int n = WideCharToMultiByte(CP_UTF8, 0, w, -1, nullptr, 0, nullptr, nullptr); std::string s(n > 0 ? n - 1 : 0, 0); if (n > 1) WideCharToMultiByte(CP_UTF8, 0, w, -1, &s[0], n, nullptr, nullptr); return s; };
    g_dir = DefaultDir();
    for (int i = 1; i < argc; i++)
    {
        std::wstring a = argv[i];
        if (a.rfind(L"--", 0) == 0)
        {
            std::string k = narrow(a.c_str() + 2);
            if (k == "dir" && i + 1 < argc) { g_dir = argv[++i]; continue; }
            if (k == "ps4" || k == "sin-consola") { opt[k] = "1"; continue; }
            if (k == "depura") { InterlockedExchange(&g_depura, 1); continue; }
            if (i + 1 < argc) opt[k] = narrow(argv[++i]);
        }
        else if (cmd.empty()) cmd = narrow(a.c_str());
    }
    if (cmd == "estado") return CmdEstado();
    if (cmd == "olvidar") return CmdOlvidar();
    if (cmd == "pad") return CmdPad();
    if (cmd == "cred-prueba")   // (prueba del cifrado DPAPI: guarda y vuelve a leer, sin red; los bytes de las claves, con ceros al final, deben volver identicos)
    {
        uint8_t rk[16] = { 0x33, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x30, 0, 0, 0, 0, 0, 0, 0, 0 }, mo[16], rk2[16], mo2[16];
        for (int i = 0; i < 16; i++) mo[i] = (uint8_t)(0xF0 - i * 7);
        mo[5] = 0;
        bool a = CredSave(std::string("k=v") + char(10) + "secreto=1234" + char(10) + "regist_key=" + Hex(rk, 16) + char(10) + "morning=" + Hex(mo, 16) + char(10));
        std::map<std::string, std::string> kv; bool b = CredLoad(kv);
        bool k1 = UnHex(kv["regist_key"], rk2, 16) && memcmp(rk, rk2, 16) == 0, k2 = UnHex(kv["morning"], mo2, 16) && memcmp(mo, mo2, 16) == 0;
        Say("cred-prueba", "guardar=%d leer=%d valor=%s clave_registro_igual=%d morning_igual=%d", a, b, kv["secreto"].c_str(), k1, k2);
        DeleteFileW(CredPath().c_str());
        return a && b && kv["secreto"] == "1234" && k1 && k2 ? 0 : 1;
    }
    if (cmd == "cred-prueba-falsa")   // (SOLO PARA PROBAR: unas credenciales inventadas en --dir, para ver el comportamiento contra un servidor local falso)
    {
        uint8_t rk[16] = { 0x33, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x30, 0, 0, 0, 0, 0, 0, 0, 0 }, mo[16];
        for (int i = 0; i < 16; i++) mo[i] = (uint8_t)(i + 1);
        bool ok = CredSave("ps5=1" + std::string("\n") + "target=1000100\nhost=" + opt["host"] + "\nregist_key=" + Hex(rk, 16) + "\nmorning=" + Hex(mo, 16) + "\nmac=001122334455\nnick=Prueba\ncuenta=AAECAwQFBgc=\n");
        Say("cred-prueba-falsa", "guardado=%d", ok);
        return ok ? 0 : 1;
    }
    if (cmd == "emparejar") return CmdEmparejar(opt["host"], opt["pin"], opt["cuenta"], opt.count("ps4") != 0);
    g_video = opt["video"] == "1";   // (2.2.43, RPINTEGRADO: ejecutar --video 1)
    if (cmd == "prueba-video")   // (2.2.43) un fichero H.264 crudo (Annex B, con AUD) por el mismo camino que la imagen de la PS5, a 60/s: --fichero F [--segundos N]
    {
        AvLog("I", "prueba-video");
        FILE* f = nullptr; if (_wfopen_s(&f, std::wstring(opt["fichero"].begin(), opt["fichero"].end()).c_str(), L"rb") || !f) { Say("prueba-video", "sin-fichero"); return 2; }
        std::vector<uint8_t> v; uint8_t tmp[65536]; size_t n; while ((n = fread(tmp, 1, sizeof tmp, f)) > 0) v.insert(v.end(), tmp, tmp + n); fclose(f);
        if (!AvIniciar()) return 3;
        AvReiniciar();
        int seg = opt["segundos"].empty() ? 0 : atoi(opt["segundos"].c_str());
        std::vector<size_t> au;   // (cada imagen empieza en su AUD: 00 00 00 01 09)
        for (size_t i = 0; i + 4 < v.size(); i++) if (v[i] == 0 && v[i + 1] == 0 && v[i + 2] == 0 && v[i + 3] == 1 && (v[i + 4] & 0x1F) == 9) au.push_back(i);
        au.push_back(v.size());
        LARGE_INTEGER fq, t0, t1; QueryPerformanceFrequency(&fq); QueryPerformanceCounter(&t0);
        int enviadas = 0;
        for (size_t k = 0; k + 1 < au.size(); k++)
        {
            if (seg > 0 && enviadas >= seg * 60) break;
            AvVideo(&v[au[k]], au[k + 1] - au[k]); enviadas++;
            for (;;) { QueryPerformanceCounter(&t1); if ((t1.QuadPart - t0.QuadPart) * 60 >= (LONGLONG)enviadas * fq.QuadPart) break; Sleep(1); }
        }
        Sleep(200);
        QueryPerformanceCounter(&t1);
        double s = (t1.QuadPart - t0.QuadPart) / (double)fq.QuadPart;
        Say("prueba-video", "enviadas=%d publicadas=%d segundos=%.1f", enviadas, AvImagenes(), s);
        if (opt["esperar"] == "1") { Say("prueba-video", "esperando (Intro para acabar)"); getchar(); }
        AvFin();
        return AvImagenes() > 0 ? 0 : 1;
    }
    if (cmd == "ejecutar") return CmdEjecutar(opt["host"], (DWORD)strtoul(opt["padre"].c_str(), nullptr, 10), opt.count("sin-consola") != 0);
    printf("CePuentePs5 (ConsoleEnhancer): estado | emparejar --host IP --pin 8cifras --cuenta BASE64 | olvidar | pad | ejecutar [--host IP] [--padre PID] [--sin-consola]\n");
    return 2;
}
