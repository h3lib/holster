// Holster's mod loader for H3VR2. MIT licence.
//
// This is libmain.so in the game's file; the game's own one is next to it as libmain_original.so. It opens the mods, and
// passes everything on to the original. No code of the game is changed in memory, only two entries in tables of imports:
//
//   the game opens libmain.so    copies the mods to where they can run, opens libs and early_mods, calls setup()
//   libmain_original's dlopen    sees libunity.so being opened
//   libunity's dlsym             hands out our own il2cpp_runtime_invoke
//   the first il2cpp_runtime_invoke, just before the first of the game's scripts, on Unity's thread:
//                                load() and late_load() of early_mods, then setup() and late_load() of mods
//
// The functions of a mod are those of Scotland2 (https://github.com/sc2ad/scotland2), and so is the order.
#include <android/log.h>
#include <dirent.h>
#include <dlfcn.h>
#include <elf.h>
#include <errno.h>
#include <fcntl.h>
#include <jni.h>
#include <link.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>

#define VERSION "0.1.0"
#define PACKAGE "com.rustltd.h3vr2"
#define MODS_FROM "/sdcard/ModData/" PACKAGE "/Modloader"
#define LOG_FOLDER "/sdcard/Android/data/" PACKAGE "/files/holster"

enum { MOST_MODS = 256, PATH = 512 };

typedef struct {
    const char* id;
    const char* version;
    uint64_t version_long;
} CModInfo;

typedef struct {
    char name[128];
    void* handle;
} Mod;

typedef struct {
    Mod list[MOST_MODS];
    int count;
} Mods;

static Mods libs, early, late;
static char copies[PATH];
static FILE* log_file;

__attribute__((format(printf, 1, 2))) static void say(const char* format, ...) {
    va_list args;
    va_start(args, format);
    char line[1024];
    vsnprintf(line, sizeof line, format, args);
    va_end(args);
    __android_log_write(ANDROID_LOG_INFO, "Holster", line);
    if (!log_file) return;
    // The last line has to be there if the next thing crashes.
    fprintf(log_file, "%s\n", line);
    fflush(log_file);
}

static void open_log(void) {
    mkdir(LOG_FOLDER, 0770);
    log_file = fopen(LOG_FOLDER "/holster-loader.log", "we");
}

// ---- Finding and copying the mods

static bool is_library(const char* name) {
    size_t n = strlen(name);
    return n > 3 && n < sizeof((Mod*)0)->name && strcmp(name + n - 3, ".so") == 0;
}

static int by_name(const void* a, const void* b) {
    return strcmp(((const Mod*)a)->name, ((const Mod*)b)->name);
}

static void list(const char* folder, Mods* found) {
    found->count = 0;
    DIR* dir = opendir(folder);
    if (!dir) return;
    for (struct dirent* e; (e = readdir(dir));) {
        if (!is_library(e->d_name)) continue;
        if (found->count == MOST_MODS) { say("%s has more than %d files; the rest is left out", folder, MOST_MODS); break; }
        Mod* m = &found->list[found->count++];
        strcpy(m->name, e->d_name);
        m->handle = NULL;
    }
    closedir(dir);
    qsort(found->list, found->count, sizeof(Mod), by_name);
}

static bool copy(const char* from, const char* to) {
    int in = open(from, O_RDONLY | O_CLOEXEC);
    if (in < 0) return false;
    int out = open(to, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0700);
    bool ok = out >= 0;
    static char buffer[1 << 16];
    ssize_t n = 0;
    while (ok && (n = read(in, buffer, sizeof buffer)) > 0)
        for (ssize_t done = 0; ok && done < n;) {
            ssize_t w = write(out, buffer + done, n - done);
            if (w <= 0) ok = false; else done += w;
        }
    ok = ok && n == 0;
    int problem = errno;
    close(in);
    if (out >= 0 && close(out) != 0) ok = false;
    errno = problem;
    return ok;
}

// Libraries can't be opened from /sdcard, so they are copied into the app's own folder. What was there before goes first:
// a mod that was removed must not load again.
static void bring(const char* kind, Mods* mods) {
    char from[PATH], to[PATH], a[PATH], b[PATH];
    snprintf(from, sizeof from, MODS_FROM "/%s", kind);
    snprintf(to, sizeof to, "%s/%s", copies, kind);
    mkdir(to, 0700);
    list(to, mods);
    for (int i = 0; i < mods->count; i++) {
        snprintf(b, sizeof b, "%s/%s", to, mods->list[i].name);
        unlink(b);
    }
    list(from, mods);
    say("%s: %d", kind, mods->count);
    int kept = 0;
    for (int i = 0; i < mods->count; i++) {
        snprintf(a, sizeof a, "%s/%s", from, mods->list[i].name);
        snprintf(b, sizeof b, "%s/%s", to, mods->list[i].name);
        if (copy(a, b)) mods->list[kept++] = mods->list[i];
        else say("  %s: can't be copied: %s", mods->list[i].name, strerror(errno));
    }
    mods->count = kept;
}

static bool find_place(void) {
    const char* homes[] = { "/data/user/0/" PACKAGE, "/data/data/" PACKAGE };
    for (int i = 0; i < 2; i++) {
        if (access(homes[i], W_OK) != 0) continue;
        snprintf(copies, sizeof copies, "%s/files", homes[i]);
        mkdir(copies, 0771);
        snprintf(copies, sizeof copies, "%s/files/holster_mods", homes[i]);
        if (mkdir(copies, 0700) == 0 || errno == EEXIST) return true;
    }
    say("There is no folder to copy the mods to: %s", strerror(errno));
    return false;
}

// ---- Calling the mods

// One that needs another is opened after it: Android finds the other by its name once that is open. So those that fail are
// tried again as long as any other one still opens.
static void open_all(const char* kind, Mods* mods) {
    char path[PATH];
    for (bool again = true; again;) {
        again = false;
        for (int i = 0; i < mods->count; i++) {
            Mod* m = &mods->list[i];
            if (m->handle) continue;
            snprintf(path, sizeof path, "%s/%s/%s", copies, kind, m->name);
            say("  %s: opening", m->name);
            m->handle = dlopen(path, RTLD_NOW | RTLD_LOCAL);
            if (m->handle) again = true;
            else say("  %s: %s", m->name, dlerror());
        }
    }
}

static void set_up(Mods* mods) {
    for (int i = 0; i < mods->count; i++) {
        Mod* m = &mods->list[i];
        void (*setup)(CModInfo*) = m->handle ? (void (*)(CModInfo*))dlsym(m->handle, "setup") : NULL;
        if (!setup) continue;
        CModInfo info = { m->name, "", 0 };
        say("  %s: setup()", m->name);
        setup(&info);
        say("  %s: is %s %s", m->name, info.id ? info.id : "?", info.version ? info.version : "?");
    }
}

static void call(Mods* mods, const char* function) {
    for (int i = 0; i < mods->count; i++) {
        Mod* m = &mods->list[i];
        void (*f)(void) = m->handle ? (void (*)(void))dlsym(m->handle, function) : NULL;
        if (!f) continue;
        say("  %s: %s()", m->name, function);
        f();
    }
}

static void game_is_ready(void) {
    say("The game is ready");
    call(&early, "load");
    call(&early, "late_load");
    open_all("mods", &late);
    set_up(&late);
    call(&late, "late_load");
    say("Done");
}

// ---- Getting called at the right moment

typedef void* (*Invoke)(const void* method, void* object, void** arguments, void** exception);

static Invoke original_invoke;
static void* (*original_dlopen)(const char*, int);
static void* (*original_dlsym)(void*, const char*);

static void* our_invoke(const void* method, void* object, void** arguments, void** exception) {
    static atomic_bool ready;
    if (!atomic_load_explicit(&ready, memory_order_relaxed) && !atomic_exchange(&ready, true)) game_is_ready();
    return original_invoke(method, object, arguments, exception);
}

static void* our_dlsym(void* library, const char* name) {
    void* found = original_dlsym(library, name);
    if (!found || !name || strcmp(name, "il2cpp_runtime_invoke") != 0) return found;
    original_invoke = (Invoke)found;
    return (void*)our_invoke;
}

typedef struct {
    uintptr_t inside;   // any address in the library
    const char* import;
    void* to;
    void** old;
    bool done;
} Swap;

static int swap_in(struct dl_phdr_info* library, size_t size, void* data) {
    (void)size;
    Swap* s = data;
    const ElfW(Dyn)* dynamic = NULL;
    uintptr_t base = library->dlpi_addr, relro = 0, relro_end = 0;
    bool here = false;
    for (int i = 0; i < library->dlpi_phnum; i++) {
        const ElfW(Phdr)* p = &library->dlpi_phdr[i];
        uintptr_t start = base + p->p_vaddr;
        if (p->p_type == PT_LOAD && s->inside >= start && s->inside < start + p->p_memsz) here = true;
        if (p->p_type == PT_DYNAMIC) dynamic = (const ElfW(Dyn)*)start;
        if (p->p_type == PT_GNU_RELRO) { relro = start; relro_end = start + p->p_memsz; }
    }
    if (!here) return 0;
    if (!dynamic) return 1;

    const ElfW(Rela)* relocations = NULL;
    const ElfW(Sym)* symbols = NULL;
    const char* names = NULL;
    size_t bytes = 0;
    for (; dynamic->d_tag != DT_NULL; dynamic++) {
        uintptr_t at = base + dynamic->d_un.d_ptr;
        if (dynamic->d_tag == DT_JMPREL) relocations = (const ElfW(Rela)*)at;
        else if (dynamic->d_tag == DT_PLTRELSZ) bytes = dynamic->d_un.d_val;
        else if (dynamic->d_tag == DT_SYMTAB) symbols = (const ElfW(Sym)*)at;
        else if (dynamic->d_tag == DT_STRTAB) names = (const char*)at;
    }
    if (!relocations || !symbols || !names) return 1;

    for (size_t i = 0; i < bytes / sizeof *relocations; i++) {
        const ElfW(Rela)* r = &relocations[i];
        if (ELF64_R_TYPE(r->r_info) != R_AARCH64_JUMP_SLOT) continue;
        if (strcmp(names + symbols[ELF64_R_SYM(r->r_info)].st_name, s->import) != 0) continue;
        void** slot = (void**)(base + r->r_offset);
        // The table is read-only after the library was opened, unless it is outside of that part.
        bool closed = (uintptr_t)slot >= relro && (uintptr_t)slot < relro_end;
        uintptr_t page = sysconf(_SC_PAGESIZE), start = (uintptr_t)slot & ~(page - 1);
        if (closed && mprotect((void*)start, page, PROT_READ | PROT_WRITE) != 0) return 1;
        *s->old = *slot;
        *slot = s->to;
        if (closed) mprotect((void*)start, page, PROT_READ);
        s->done = true;
        return 1;
    }
    return 1;
}

static bool swap(void* library, const char* import, void* to, void** old) {
    void* inside = dlsym(library, "JNI_OnLoad");
    if (!inside) return false;
    Swap s = { (uintptr_t)inside, import, to, old, false };
    dl_iterate_phdr(swap_in, &s);
    return s.done;
}

static void* our_dlopen(const char* path, int flags) {
    void* library = original_dlopen(path, flags);
    static bool seen;
    if (library && !seen && path && strstr(path, "libunity.so")) {
        seen = true;
        if (!swap(library, "dlsym", (void*)our_dlsym, (void**)&original_dlsym)) say("The engine is different from what this loader knows; no mod is loaded");
    }
    return library;
}

static void* open_original(void) {
    Dl_info self;
    char path[PATH];
    if (dladdr((void*)open_original, &self) && self.dli_fname && strrchr(self.dli_fname, '/')) {
        int folder = (int)(strrchr(self.dli_fname, '/') - self.dli_fname);
        snprintf(path, sizeof path, "%.*s/libmain_original.so", folder, self.dli_fname);
        void* found = dlopen(path, RTLD_NOW);
        if (found) return found;
    }
    return dlopen("libmain_original.so", RTLD_NOW);
}

JNIEXPORT jint JNI_OnLoad(JavaVM* vm, void* reserved) {
    static void* original;
    if (!original) {
        open_log();
        say("Holster's mod loader " VERSION);
        original = open_original();
        if (!original) {
            say("The game can't start: %s", dlerror());
            return JNI_ERR;
        }
        if (!swap(original, "dlopen", (void*)our_dlopen, (void**)&original_dlopen)) say("The game is different from what this loader knows; no mod is loaded");
        else if (find_place()) {
            bring("libs", &libs);
            bring("early_mods", &early);
            bring("mods", &late);
            open_all("libs", &libs);
            open_all("early_mods", &early);
            set_up(&early);
        }
    }
    jint (*start)(JavaVM*, void*) = (jint (*)(JavaVM*, void*))dlsym(original, "JNI_OnLoad");
    return start ? start(vm, reserved) : JNI_ERR;
}
