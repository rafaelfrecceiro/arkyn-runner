/* Núcleo libretro sintético para o teste OpenGlRunnerTests. Não lê o conteúdo da ROM. */
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
#include <string.h>

#define API __declspec(dllexport)

typedef void (*callback)(void);
typedef void *(*proc_address)(const char *);
typedef bool (*environment)(unsigned, void *);
typedef void (*video)(const void *, unsigned, unsigned, size_t);

struct hw_render {
    unsigned type;
    callback reset;
    uintptr_t (*framebuffer)(void);
    proc_address proc;
    bool depth, stencil, bottom_left;
    unsigned major, minor;
    bool cache;
    callback destroy;
    bool debug;
};

struct game_info { const char *path; const void *data; size_t size; const char *meta; };
struct system_info { const char *name, *version, *extensions; bool fullpath, block_extract; };
struct geometry { unsigned width, height, max_width, max_height; float aspect; };
struct av_info { struct geometry geometry; double fps, sample_rate; };

static environment env;
static video present;
static struct hw_render hw;
static unsigned frame;
static bool context_ok, resized;
static void (*bind_framebuffer)(unsigned, unsigned);
static void (*clear_color)(float, float, float, float);
static void (*clear)(unsigned);
static void (*scissor)(int, int, int, int);
static void (*enable)(unsigned);
static void (*disable)(unsigned);

static void context_reset(void)
{
    bind_framebuffer = hw.proc("glBindFramebuffer");
    clear_color = hw.proc("glClearColor");
    clear = hw.proc("glClear");
    scissor = hw.proc("glScissor");
    enable = hw.proc("glEnable");
    disable = hw.proc("glDisable");
    context_ok = bind_framebuffer && clear_color && clear && scissor && enable && disable && hw.framebuffer();
}

static void context_destroy(void) { context_ok = false; }

API unsigned retro_api_version(void) { return 1; }
API void retro_set_environment(environment cb) { env = cb; }
API void retro_set_video_refresh(video cb) { present = cb; }
API void retro_set_audio_sample(callback cb) {}
API void retro_set_audio_sample_batch(callback cb) {}
API void retro_set_input_poll(callback cb) {}
API void retro_set_input_state(callback cb) {}
API void retro_init(void) {}
API void retro_deinit(void) {}
API void retro_get_system_info(struct system_info *info)
{
    *info = (struct system_info){"OpenGL Arkyn", "1", "bin", true, false};
}
API void retro_get_system_av_info(struct av_info *av)
{
    *av = (struct av_info){{64, 48, 96, 64, 4.0f / 3.0f}, 60, 48000};
}
API bool retro_load_game(const struct game_info *game)
{
    unsigned type = 0;
    if (!env(56, &type) || type != 3 || !env(44 | 0x10000, NULL))
        return false;
    bool core = strstr(game->path, "core.bin") != NULL;
    bool experimental = strstr(game->path, "experimental.bin") != NULL;
    hw = (struct hw_render){core ? 3 : 1, context_reset, NULL, NULL, true, !experimental, core,
                            core ? 3 : 0, core ? 3 : 0, false, context_destroy, false};
    return env(experimental ? 14 | 0x10000 : 14, &hw);
}
API void retro_set_controller_port_device(unsigned port, unsigned device) {}
API void retro_unload_game(void) {}
API void retro_reset(void) { frame = 0; resized = false; }
API size_t retro_serialize_size(void) { return sizeof(frame); }
API bool retro_serialize(void *data, size_t size)
{
    if (!context_ok || size != sizeof(frame)) return false;
    memcpy(data, &frame, size);
    return true;
}
API bool retro_unserialize(const void *data, size_t size)
{
    if (!context_ok || size != sizeof(frame)) return false;
    memcpy(&frame, data, size);
    return true;
}
API void *retro_get_memory_data(unsigned id) { return NULL; }
API size_t retro_get_memory_size(unsigned id) { return 0; }

API void retro_run(void)
{
    if (!context_ok) return;
    if (++frame == 2) {
        present(NULL, 0, 0, 0);
        return;
    }
    if (frame == 3) {
        struct av_info av = {{96, 72, 96, 72, 4.0f / 3.0f}, 60, 48000};
        resized = env(32, &av);
    }
    unsigned width = resized ? 96 : 64;
    unsigned height = resized ? 72 : 48;
    bind_framebuffer(0x8D40, (unsigned)hw.framebuffer());
    disable(0x0C11);
    clear_color(0, 0, 1, 1);
    clear(0x4000 | 0x100 | 0x400);
    enable(0x0C11);
    scissor(0, hw.bottom_left ? height / 2 : 0, width, height / 2);
    clear_color(1, 0, 0, 1);
    clear(0x4000);
    disable(0x0C11);
    present((void *)UINTPTR_MAX, width, height, 0);
}
