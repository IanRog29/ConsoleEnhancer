// MochiNrApi.h - the versioned C ABI of MochizukiNrRuntime.dll / LmxxfNrRuntime.dll ("LmxxfNrGetApi"), as ConsoleEnhancer's
// PrismaNrAmd.dll uses it ("DLSS 5" on AMD graphics cards).
//
// Where it comes from (MIT; the notices are in licencias\amd\):
//  - the ABI: lmxxf's standalone runtime API (include/LmxxfNrApi.h, https://github.com/lmxxf/dlss5-on-amd-9070xt-porting,
//    MIT, Copyright (c) 2026 Kien; contributed by TheAutomatic), kept by mochizuki0323's DLSSNR-AMD ("Mochi", MIT, Copyright (c)
//    2026 mochizuki0323) and AMDNR's Mochi runtime (https://github.com/3zwr1/AMD-NR---OptiScaler);
//  - this header follows src/nrtest/MochiNrApi.h and src/mochinr/MochizukiNrControls.h of DLSSNR-AMD-Magpie
//    (https://github.com/mcw1988/DLSSNR-AMD-Magpie, MIT, Copyright (c) 2026 mcw1988): only what ConsoleEnhancer uses, the
//    field order unchanged (struct_size versioning: a shorter struct leaves the later fields at the runtime's defaults).
#pragma once
#include <stdint.h>
#include <stddef.h>

extern "C" {

#define MOCHI_NR_ABI_VERSION 1u
#define MOCHI_NR_CREATE_FLAG_ZERO_OUTPUT_FALLBACK (1u << 0)
#define MOCHI_NR_CREATE_FLAG_ACO (1u << 1)

enum MochiNrStatus { MOCHI_NR_OK = 0, MOCHI_NR_UNSUPPORTED_ABI = 1, MOCHI_NR_INVALID_ARGUMENT = 2, MOCHI_NR_NOT_IMPLEMENTED = 3,
                     MOCHI_NR_UNAVAILABLE = 4, MOCHI_NR_FAILED = 5 };

typedef struct MochiNrCapabilities {
    uint32_t struct_size, abi_version, max_input_width, max_input_height, history_supported, overlap_supported, graph_supported,
             hip_ready, gfx1201_target;
} MochiNrCapabilities;

typedef struct MochiNrCreateInfo {
    uint32_t struct_size;
    void* device;                     // ID3D12Device*
    void* queue;                      // ID3D12CommandQueue*
    const wchar_t* assets_directory;
    uint32_t flags;
} MochiNrCreateInfo;

#define MOCHI_NR_FRAME_FLAG_STRENGTH (1u << 0)
#define MOCHI_NR_FRAME_FLAG_TEMPORAL (1u << 3)
#define MOCHI_NR_FRAME_FLAG_STYLE (1u << 5)
#define MOCHI_NR_FRAME_FLAG_ANTI_HALO (1u << 12)

typedef struct MochiNrFrameInfo {
    uint32_t struct_size;
    uint64_t session_id, frame_id, list_generation;
    void* command_list;
    uint32_t color_width, color_height;
    void* color;
    uint32_t color_state;
    uint32_t flags;
    float transfer_strength, color_strength;
    uint32_t debug_view;
    float model_scale;
    uint32_t passes;
    void* motion;
    uint32_t motion_state, motion_width, motion_height;
    float motion_scale_x, motion_scale_y;
    uint32_t reset;
    float smooth_threshold, smooth_strength;
    uint32_t style;
    void* depth;
    uint32_t depth_state, depth_inverted;
} MochiNrFrameInfo;

typedef struct MochiNrJob {
    uint32_t struct_size;
    void* handle;
    void* private_output;             // ID3D12Resource*
    void* first_pass_output;
} MochiNrJob;

typedef struct MochiNrApi {
    uint32_t struct_size, abi_version;
    int32_t (*QueryCapabilities)(MochiNrCapabilities* out);
    int32_t (*Create)(const MochiNrCreateInfo* info, void** context);
    int32_t (*Destroy)(void* context);
    int32_t (*PrepareSession)(void* context);
    int32_t (*PrepareFrame)(void* context, const MochiNrFrameInfo* info, MochiNrJob* job);
    int32_t (*RecordInputs)(void* context, void* job, void* command_list);
    int32_t (*EnqueueHip)(void* context, void* job, void* command_queue);
    int32_t (*RecordOutputs)(void* context, void* job, void* command_list);
    int32_t (*ExecuteAfterProducer)(void* context, void* job, void* command_queue);
    int32_t (*CancelUnsubmitted)(void* context, void* job);
    int32_t (*Poll)(void* context, void* job, uint32_t* state);
    int32_t (*Retire)(void* context, void* job);
    int32_t (*ResetHistory)(void* context);
    int32_t (*Drain)(void* context);
    int32_t (*GetStatus)(void* context, char* buf, uint32_t buf_chars);
    int32_t (*GetLastError)(char* buf, uint32_t buf_chars);
} MochiNrApi;

typedef int32_t (*PFN_MochiNrGetApi)(uint32_t abi_version, MochiNrApi* out);

// MochizukiNrRuntime.dll's own exports (a missing one = an older runtime)
typedef struct MochizukiNrPassControls {
    uint32_t used, style;
    float intensity, local_tone, local_structure, skin_structure;
    uint32_t automatic_mask, reserved;
} MochizukiNrPassControls;

typedef struct MochizukiNrControls {
    uint32_t struct_size, flags;
    float intensity;
    uint32_t style;
    float local_tone, local_structure, skin_structure;
    uint32_t automatic_mask;
    float max_ratio, history_strength, white_point;
    uint32_t apply_model, linear_input, max_passes, drs_mode, reserved[3];
    MochizukiNrPassControls pass[2];
    uint32_t preprocess, preprocess_exposure;
    float preprocess_bias_ev;
    uint32_t preprocess_curve;
    float preprocess_contrast, preprocess_saturation, anti_halo_margin;
    uint32_t enlarge_mode, classic_scaler, noise_every_frame;
    uint32_t renodx;                  // RenoDX stage (MIT, Carlos Lopez Jr. and contributors): 0 = the network on its own
} MochizukiNrControls;

typedef int32_t (*PFN_MochizukiNrSetControls)(void* context, const MochizukiNrControls* controls);
typedef int32_t (*PFN_MochizukiNrGetControlDefaults)(MochizukiNrControls* controls);

} // extern "C"
