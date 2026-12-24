/* Native Windows ARM64 diagnostic for sheng. Build with llvm-mingw:
 * aarch64-w64-mingw32-clang -O2 -Wall -Wextra -Werror WinShengCpuVerify.c -o WinShengCpuVerify.exe -lpowrprof
 * Short active windows only. Never write a vote, enable counters or load a driver.
 */
#include <windows.h>
#include <powrprof.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>

#define GET_STATUS 0x80002000u
#define GET_EPSS 0x80006020u
#define GET_LUT 0x80006024u
#define SAMPLE_IRQ 0x80006028u
#define PRIME 7
#define WINDOWS 16

typedef struct {
    LONG temperature;
    DWORD zone, count[4], level[4], khz[4];
} Status;
_Static_assert(sizeof(Status) == 56, "SM8550Perf GET_STATUS ABI");

static int sample(HANDLE driver, Status *s) {
    DWORD size = 0;
    if (!DeviceIoControl(driver, GET_STATUS, NULL, 0, s, sizeof(*s), &size, NULL) ||
        size != sizeof(*s) || !s->count[3] || s->count[3] > 40 ||
        s->level[3] >= s->count[3] || s->khz[3] == 0 || s->khz[3] > 3187200 ||
        s->temperature <= 0 || s->temperature >= 90000 || s->zone) {
        fputs("Stop: invalid status, thermal mitigation or high sensor temperature.\n", stderr);
        return 0;
    }
    return 1;
}

static LONG WINAPI unsupported(EXCEPTION_POINTERS *e) {
    DWORD code = e->ExceptionRecord->ExceptionCode;
    if (code == EXCEPTION_ILLEGAL_INSTRUCTION || code == EXCEPTION_PRIV_INSTRUCTION) {
        fputs("The OS does not permit user-mode cycle counting.\n", stderr);
        ExitProcess(4);
    }
    return EXCEPTION_CONTINUE_SEARCH;
}

static uint64_t cycles(void) {
    uint64_t result;
    __asm__ volatile("isb; mrs %0, PMCCNTR_EL0; isb" : "=r"(result) :: "memory");
    return result;
}

typedef struct {
    DWORD seq, request, readback, domain, retries, mismatches, peak, samples;
} Observation;
typedef struct { DWORD version; Observation cpu[3]; } Report;
typedef struct {
    DWORD count, per_core, rows[40];
    Observation obs;
    DWORD state, irq, busy, ceiling;
} Detail;
typedef struct { DWORD version; Detail cpu[3]; } Details;
_Static_assert(sizeof(Report) == 100 && sizeof(Details) == 652, "EPSS ABI");

static int read_cache(HANDLE driver, DWORD code, void *buf, DWORD len) {
    DWORD n = 0;
    return DeviceIoControl(driver, code, NULL, 0, buf, len, &n, NULL) && n == len;
}

static DWORD lut_khz(DWORD row) {
    return row >> 30 ? (row & 255u) * 19200u : 300000u;
}

/* Opt in only on a matching 2.3.6 trial. No register address is accepted. */
static int verify_lut(HANDLE driver, Details *d) {
    const DWORD high[] = {2016000, 2803200, 3187200};
    Status s;
    if (!sample(driver, &s) || !read_cache(driver, GET_LUT, d, sizeof(*d)) || d->version != 1) return 0;
    for (unsigned i=0; i<3; ++i) {
        Detail *p = &d->cpu[i];
        if (p->count < 2 || p->count > 40 || p->count != s.count[i+1] || p->per_core > 1) return 0;
        DWORD last = 0;
        for (DWORD j=0; j<p->count; ++j) {
            DWORD khz = lut_khz(p->rows[j]);
            if (khz <= last || khz > high[i]) return 0;
            last = khz;
        }
        if (last != high[i]) return 0;
        for (DWORD j=p->count-2; j<p->count; ++j) {
            DWORD r = p->rows[j];
            printf("Domain %u row %lu: %lu kHz, core_count=%lu, per_core=%lu\n",
                i+1, j, lut_khz(r), (r>>16)&7u, p->per_core);
        }
    }
    return 1;
}

/* Count a cached sequence at most once. The asynchronous driver tick can
 * span several windows. Only the cycle estimate covers the current window. */
static void print_feedback(const Observation *o) {
    if (!o || !o->seq) { printf(",,,,,,,,"); return; }
    printf(",%lu,%lu,%lu,%lu,%lu,%lu,%lu,%lu", o->seq, o->request, o->readback,
           o->domain, o->retries, o->mismatches, o->peak, o->samples);
}

static int run(HANDLE driver, int diagnostic) {
    LARGE_INTEGER freq, begin, now;
    // PROCESSOR_POWER_INFORMATION is absent in some MinGW headers.
    struct { ULONG Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; } info[8];
    if (CallNtPowerInformation(ProcessorInformation, NULL, 0, info, sizeof(info)) ||
        info[PRIME].Number != PRIME || !QueryPerformanceFrequency(&freq) ||
        !SetThreadAffinityMask(GetCurrentThread(), 1u << PRIME)) return 2;
    printf("Windows PPM CPU 7 max: %lu MHz\n", info[PRIME].MaxMhz);
    Details details = {0};
    if (diagnostic && !verify_lut(driver, &details)) {
        fputs("No valid diagnostic driver and LUT. No sample requested.\n", stderr);
        return 6;
    }
    DWORD previous = details.cpu[2].obs.seq;
    unsigned distinct = 0, at_top = 0, bit2 = 0, invalid = 0;
    DWORD best_domain = 0;
    puts("window,temperature_C,request_start_MHz,request_end_MHz,cycles_per_us,seq,prior_kHz,readback_kHz,domain_kHz,retries,mismatches,peak_domain_at_top_kHz,top_samples,prime_state,prime_irq,prime_busy_pct,prime_ceiling_kHz,gold_request_kHz,gold_domain_kHz,gold_irq");
    unsigned valid = 0;
    double best = 0;
    for (int i = 0; i < WINDOWS; i++) {
        Status a,b;
        if (!sample(driver, &a) || GetCurrentProcessorNumber() != PRIME) return 3;
        if (diagnostic && !read_cache(driver, SAMPLE_IRQ, NULL, 0)) return 6;
        QueryPerformanceCounter(&begin);
        uint64_t start = cycles();
        do {
            for (int j=0; j<256; ++j) __asm__ volatile("nop");
            QueryPerformanceCounter(&now);
        } while (now.QuadPart - begin.QuadPart < freq.QuadPart/100);
        uint64_t end = cycles();
        QueryPerformanceCounter(&now);
        if (GetCurrentProcessorNumber() != PRIME || !sample(driver, &b)) return 3;
        double seconds = (double)(now.QuadPart - begin.QuadPart)/freq.QuadPart;
        if (seconds <= 0 || seconds > 0.015 || end <= start) continue;
        double mhz = (double)(end-start) / seconds / 1e6;
        if (mhz > 3250 || mhz < 100) continue;  /* reset or unavailable */
        printf("%d,%.1f,%.1f,%.1f,%.2f", i+1, b.temperature/1000.,
               a.khz[3]/1000., b.khz[3]/1000., mhz);
        Report report;
        const Observation *o = NULL;
        if (diagnostic) {
            if (!read_cache(driver, GET_LUT, &details, sizeof(details)) || details.version != 1) return 6;
            o = &details.cpu[2].obs;
        } else if (read_cache(driver, GET_EPSS, &report, sizeof(report)) && report.version == 1) {
            o = &report.cpu[2];
        }
        if (o && o->seq && o->seq != previous) {
            previous = o->seq;
            ++distinct;
            print_feedback(o);
            if (o->request == 3187200 && o->readback == 3187200 && o->domain) {
                ++at_top;
                if (o->domain > best_domain) best_domain = o->domain;
                if (diagnostic) {
                    DWORD irq = details.cpu[2].irq;
                    if (irq == 0xffffffffu) ++invalid;
                    else if (irq & 4u) ++bit2;
                }
            }
            if (diagnostic) {
                Detail *p = &details.cpu[2], *g = &details.cpu[1];
                printf(",0x%08lx,0x%08lx,%lu,%lu", p->state, p->irq, p->busy, p->ceiling);
                if (g->obs.seq == o->seq) printf(",%lu,%lu,0x%08lx", g->obs.request, g->obs.domain, g->irq);
                else printf(",,,");
            } else printf(",,,,,,,");
        } else printf(",,,,,,,,,,,,,,,");
        putchar('\n');
        if (a.khz[3] == 3187200 && b.khz[3] == 3187200) {
            valid++;
            if (mhz > best) best = mhz;
        }
    }
    if (distinct) printf("%u distinct observations, %u matched top requests with a valid domain sample.\n", distinct, at_top);
    if (at_top) printf("Highest domain at matching top request in this run: %.1f MHz\n", best_domain/1000.);
    if (diagnostic && at_top) printf("Prime interrupt status bit 2 seen in %u/%u valid top samples (may be latched).\n", bit2, at_top-invalid);
    if (diagnostic && !distinct) return 6;
    if (!valid) { puts("No valid window with peak requests at both ends."); return 5; }
    printf("Peak request at both ends: %u windows, best interval average %.2f MHz\n", valid, best);
    return 0;
}

int main(int argc, char **argv) {
    int diagnostic = argc == 2 && strcmp(argv[1], "--diagnostics") == 0;
    if (argc > 1 && !diagnostic) { fputs("Usage: WinShengCpuVerify [--diagnostics]\n", stderr); return 1; }
    if (GetActiveProcessorCount(ALL_PROCESSOR_GROUPS) != 8) return 1;
    HANDLE driver = CreateFileW(L"\\\\.\\SM8550Perf", GENERIC_READ,
        FILE_SHARE_READ|FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL);
    if (driver == INVALID_HANDLE_VALUE) { fputs("SM8550Perf unavailable.\n", stderr); return 1; }
    SetUnhandledExceptionFilter(unsupported);
    int rc = run(driver, diagnostic);
    CloseHandle(driver);
    return rc;
}
