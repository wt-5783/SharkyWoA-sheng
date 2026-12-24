"""Replay translation IRQs, BO retirement and VMA lifetimes using patched KMD C code."""
import argparse
from pathlib import Path
import subprocess
import tempfile

STUBS = r'''
#include <assert.h>
#include <stddef.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include "a740_sched.h"
#include "disp_ubwc.h"
typedef uint32_t ULONG;
typedef uint16_t USHORT;
typedef int32_t LONG;
typedef int BOOLEAN;
#define VOID void
#define TRUE 1
#define FALSE 0
#define A740_BO_MAX_ACTIVE_ASIDS 4u
#define InterlockedCompareExchange(p,a,b) (*(p))
#define CONTAINING_RECORD(p,t,f) ((t*)((char*)(p)-offsetof(t,f)))
typedef unsigned long long ULONGLONG;
typedef void *PVOID;
typedef struct Entry { struct Entry *Flink, *Blink; } LIST_ENTRY, *PLIST_ENTRY;
typedef struct { ULONG fence[4]; ULONGLONG ttbr; } A740_AS;
typedef struct { LIST_ENTRY Link; A740_AS *As; ULONGLONG Iova; BOOLEAN Softpinned, PtesMapped; } A740_BO_VMA;
typedef struct { LIST_ENTRY BoLink; PVOID Owner; } BO_OWN;
typedef struct {
    ULONG LastFence; USHORT OwnerAsid; LONG ActiveAsids[4];
    LIST_ENTRY Vmas, Maps, Owners, Link;
    ULONG SubmitPins, Handle, Size, LastWriteFence, UntrackedAccess, Refs;
    ULONG Flags, Madv, MdssIova, DisplaySeen;
    LONG LastWriteEpoch, LastWriteFenceByRing[A740_NR_RINGS];
    ULONGLONG LastUsed100ns, Iova;
    BOOLEAN VidMmBacked, VidMmResident, VidMmEvicting, Evicted, EvictBusy;
    BOOLEAN Contiguous, ScatteredWc, IsCompositorBo, HasVmBind;
    PVOID Mdl, KernelVa;
    A740_AS *PrimaryAs;
} A740_BO;
static LIST_ENTRY g_Bos;
#define MSM_MADV_WILLNEED 0u
#define MSM_BO_SCANOUT 1u
static void InitializeListHead(PLIST_ENTRY h) { h->Blink=h->Flink=h; }
static int IsListEmpty(PLIST_ENTRY h) { return h->Flink==h; }
static void InsertTailList(PLIST_ENTRY h, PLIST_ENTRY e) {
    e->Blink=h->Blink; e->Flink=h; h->Blink->Flink=e; h->Blink=e;
}
static void RemoveEntryList(PLIST_ENTRY e) { e->Blink->Flink=e->Flink; e->Flink->Blink=e->Blink; }
static void BoUpdateSharedListLocked(A740_BO *bo) { (void)bo; }
static ULONGLONG HwAsTtbr0Pa(A740_AS *as) { return as ? as->ttbr : 0; }
static ULONG seen[32], n, failed, retired[32], num_retired;
static ULONG HwAsLastRingFence(A740_AS *as, ULONG r) { return as->fence[r]; }
static ULONG HwAsidLastFence(USHORT id) { return 1000u + id; }
static int HwIsFenceDonePublic(ULONG f) {
    for (ULONG i=0; i<num_retired; ++i) if (retired[i]==f) return 1;
    return 0;
}
static int HwWaitFence(ULONG f, ULONG ms) {
    assert(ms==2000 && n<32 && num_retired<32);
    seen[n++]=f;
    if (f==failed) return 0;
    retired[num_retired++]=f;
    return 1;
}
typedef struct { A740_BO *Bo; int Desc; } A740_ALLOCATION;
typedef struct { int value; } LARGE_INTEGER;
#define PASSIVE_LEVEL 0
#define STATUS_SUCCESS 0
#define KeGetCurrentIrql() irql
#define KeWaitForSingleObject(lock,why,mode,alert,timeout) take_lock(timeout)
#define KeReleaseMutex(lock,wait) release_lock()
static unsigned irql, locked, contended, draining;
static ULONG epoch=1;
static ULONG HwRecoveryEpoch(void) { return epoch; }
static int DispRecoveryDrainReady(void) { return !draining; }
static char log_line[256];
static void LogPrint(const char *fmt, ...) {
    assert(!locked);
    va_list ap; va_start(ap,fmt); vsnprintf(log_line,sizeof(log_line),fmt,ap); va_end(ap);
}
static ULONGLONG ticks;
static A740_BO *publish;
static int take_lock(LARGE_INTEGER *timeout) {
    assert(!irql && !locked);
    if (timeout && contended) return 1;
    locked=1; return 0;
}
static void release_lock(void) { assert(locked); locked=0; }
static A740_BO *paging, *reopen_bo;
static BO_OWN *reopen_owner;
static void BoLockVidMmVmasLocked(A740_BO *bo) {
    assert(locked && !paging && bo->VidMmBacked); paging=bo; ++bo->Refs;
}
static int BoUnlockVidMmVmasLocked(A740_BO *bo) {
    assert(locked && paging==bo); paging=NULL; return --bo->Refs!=0;
}
static void BoFreeLocked(A740_BO *bo, int force) { assert(!bo->Refs && !force); }
static void BoUnmapDetachedVmas(PLIST_ENTRY list, ULONG size) {
    assert(!locked && paging && size==paging->Size && !IsListEmpty(list));
    RemoveEntryList(list->Flink);
}
static int MsmExplicitProducer(int *d, ULONG h, ULONG sz, ULONG w, int pin, int untracked) {
    return *d && h && sz && w && !pin && !untracked;
}
static ULONGLONG KeQueryInterruptTime(void) { return ticks; }
static int HwWedged(void) { return 0; }
static void MsmSleepUs(ULONG us) {
    assert(!locked); ticks+=us*10u;
    if (reopen_bo) {
        assert(paging==reopen_bo && reopen_bo->SubmitPins==1);
        InsertTailList(&reopen_bo->Owners,&reopen_owner->BoLink);
        reopen_bo->SubmitPins=0; reopen_bo=NULL;
    }
    if (publish) { publish->LastWriteFence=888; publish->SubmitPins=0; publish=NULL; }
}
static int HwWaitFenceEx(ULONG f, ULONG ms, int reset) {
    assert(!locked && ms && !reset); ticks+=10000;
    return HwWaitFence(f,2000);
}
'''
CASES = r'''
static void vma_cases(void) {
    A740_AS a={.ttbr=0xaffcab000ULL}, other={.ttbr=0x12345000};
    A740_BO bo={.Refs=1,.Size=0x40000,.Handle=42,.Mdl=&a,.PrimaryAs=&a,.Iova=0x22aa4000};
    A740_BO_VMA v={.As=&a,.Iova=bo.Iova,.PtesMapped=1};
    BO_OWN open={.Owner=&a};
    LIST_ENTRY out;
    InitializeListHead(&out);
    InitializeListHead(&bo.Vmas); InitializeListHead(&bo.Maps); InitializeListHead(&bo.Owners);
    InitializeListHead(&g_Bos); InsertTailList(&g_Bos,&bo.Link);
    assert(BoCanEvictLocked(&bo,5000,100));
    bo.SubmitPins=1; assert(!BoCanEvictLocked(&bo,5000,100)); bo.SubmitPins=0;
    bo.VidMmBacked=1; assert(!BoCanEvictLocked(&bo,5000,100)); bo.VidMmBacked=0;
    bo.Madv=1; assert(!BoCanEvictLocked(&bo,5000,100)); bo.Madv=MSM_MADV_WILLNEED;
    InsertTailList(&bo.Vmas,&v.Link);
    assert(!BoCanEvictLocked(&bo,5000,100));
    v.Softpinned=1; bo.EvictBusy=1; bo.Refs++;
    assert(!BoHasEvictableStorageLocked(&bo)); /* VMA appeared during copy */
    bo.EvictBusy=0; bo.Refs--;
    assert(!BoCanEvictLocked(&bo,5000,100));
    MsmLogFaultVma(a.ttbr,0x22aa5000);
    assert(strstr(log_line,"h=42 offset=0x1000 mapped=1 resident=1"));
    MsmLogFaultVma(other.ttbr,v.Iova); assert(strstr(log_line,"not found"));
    MsmLogFaultVma(a.ttbr,v.Iova+bo.Size); assert(strstr(log_line,"not found"));
    contended=1; MsmLogFaultVma(a.ttbr,v.Iova); assert(strstr(log_line,"busy")); contended=0;
    assert(!OwnHasAnyProcessLocked(&a,&bo));
    take_lock(NULL);
    bo.VidMmBacked=1; bo.SubmitPins=1; reopen_bo=&bo; reopen_owner=&open;
    assert(BoDetachAsVmaLocked(&a,&bo,&a,&out));
    assert(!reopen_bo && !paging && bo.Refs==1 && locked);
    assert(IsListEmpty(&out) && BoFindVmaLocked(&bo,&a)==&v && bo.Iova==v.Iova);
    open.Owner=&other;
    assert(BoDetachAsVmaLocked(&a,&bo,&a,&out));
    assert(!paging && bo.Refs==1 && locked && IsListEmpty(&out) && IsListEmpty(&bo.Vmas));
    bo.VidMmBacked=0; bo.Iova=v.Iova; bo.PrimaryAs=&a;
    InsertTailList(&bo.Vmas,&v.Link);
    assert(BoDetachAsVmaLocked(&a,&bo,&a,&out));
    release_lock();
    assert(out.Flink==&v.Link && !bo.Iova && !bo.PrimaryAs && BoCanEvictLocked(&bo,5000,100));
    RemoveEntryList(&bo.Link);
    puts("PASS: CP-first fault, VMA lookup, idle eviction exclusions and shared BO reopen");
}
static int extend(ULONG irq, ULONG retry) {
    return A740HangcheckShouldExtend(185328,185328,0x899,0x899,0x2780000,0x2780000,
        0,0,0,38642191,0xe19007,irq,0,retry);
}
int main(void) {
    vma_cases();
    ticks=0;
    int fault=A740TranslationFault(0x800000,0x80000402);
    assert(fault && !A740TranslationFault(0x800000,0x400));
    assert(!A740TranslationFault(0x100000,0x80000402));
    /* The CP IRQ captured the only live FSR before the W1C clear. */
    int latched = A740TranslationFault(0x200,0x80000402);
    assert(latched);
    latched |= A740TranslationFault(0x800000,0x400);
    assert(latched && !A740TranslationFault(0x200,0x400));
    assert(!A740TranslationFault(0x200,0x80000408));
    assert(!A740TranslationFault(0,0x80000402));
    assert(!A740TranslationFault(0x200,0xffffffffu));
    assert(!A740TranslationFault(0xffffffffu,0x80000402));
    assert(A740TranslationFault(0x800200,0x402));
    assert(!extend(A740HangcheckErrors(0,latched),0));
    for (unsigned i=0; i<3; ++i) {
        assert(extend(0,i)); /* original busy-only false progress */
        assert(!extend(A740HangcheckErrors(0x800000,0),i));
        assert(!extend(A740HangcheckErrors(0,fault),i)); /* ISR + FSR cleared */
    }
    assert(extend(A740HangcheckErrors(0,0),0)); /* fresh generation */
    assert(!extend(0,3));
    A740_AS a={.fence={185340,0,185334,0}}, b={.fence={0,185335,185333,0}};
    A740_BO_VMA x={.As=&a}, y={.As=&b};
    A740_BO bo={0};
    bo.Vmas.Flink=&x.Link; x.Link.Flink=&y.Link; y.Link.Flink=&bo.Vmas;
    bo.LastFence=185340;
    retired[num_retired++]=185340;
    assert(BoPendingFenceLocked(&bo)==185335 || BoPendingFenceLocked(&bo)==185334);
    BO_FENCES set={0};
    CollectBoFencesLocked(&set,&bo);
    assert(set.Ring[2]==185334);
    a.fence[2]=185400; /* future work cannot extend this snapshot */
    assert(DrainFences(&set) && n==2 && seen[0]==185335 && seen[1]==185334);
    assert(BoPendingFenceLocked(&bo)==185400);
    failed=185400;
    assert(!DrainAsFences(&a));
    failed=0;
    assert(DrainAsFences(&a));
    b.fence[2]=0;
    assert(!BoPendingFenceLocked(&bo));
    bo.OwnerAsid=7; bo.ActiveAsids[3]=9;
    BO_FENCES ids={0}; CollectBoFencesLocked(&ids,&bo);
    assert(DrainFences(&ids) && seen[n-2]==1007 && seen[n-1]==1009);
    set=(BO_FENCES){0}; a.fence[2]=0xfffffffeu; b.fence[2]=2u;
    CollectAsFences(&set,&a); CollectAsFences(&set,&b);
    assert(set.Ring[2]==2u);
    A740_ALLOCATION al={&bo,1};
    bo.Handle=1; bo.Size=100; bo.SubmitPins=1; bo.LastWriteFence=185340; bo.LastWriteEpoch=1;
    BOOLEAN pin=0;
    assert(!MsmScanoutFence(&al,&pin) && pin && !MsmTryPresentReady(&al));
    assert(!MsmWaitPresentReady(&al,1) && ticks==10000 && !locked);
    publish=&bo;
    assert(MsmWaitPresentReady(&al,5) && seen[n-1]==888 && !locked);
    irql=2;
    assert(MsmTryPresentReady(&al));
    bo.LastWriteFenceByRing[2]=887;
    assert(!MsmTryPresentReady(&al)); /* completed ring 0 cannot hide ring 2 */
    irql=0;
    assert(MsmWaitPresentReady(&al,5) && seen[n-1]==887 && MsmTryPresentReady(&al));
    draining=1;
    assert(!MsmTryPresentReady(&al) && !MsmWaitPresentReady(&al,1) && !locked);
    draining=0;
    irql=2; epoch++;
    assert(!MsmTryPresentReady(&al)); /* stale explicit write after reset */
    bo.LastWriteEpoch=(LONG)epoch;
    bo.UntrackedAccess=1;
    assert(!MsmTryPresentReady(&al)); /* no guessing from the newest fence */
    irql=0; contended=1; assert(!MsmTryPresentReady(&al)); contended=0;
    a.fence[0]=910; a.fence[2]=909; b.fence[2]=0;
    assert(!MsmTryPresentReady(&al));
    failed=909; assert(!MsmWaitPresentReady(&al,10) && !locked);
    assert(seen[n-2]==910 && seen[n-1]==909);
    failed=0; assert(MsmWaitPresentReady(&al,10) && MsmTryPresentReady(&al));
    puts("PASS: unpublished stamps, pin timeout, lock contention, DIRQL deferral and copy waits");
    puts("PASS: translation fault, cleared IRQ, legitimate progress, four FIFO drains, wrap and wait failure");
    return 0;
}
'''


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('kmd', type=Path)
    parser.add_argument('cc')
    parser.add_argument('--sanitize', action='store_true')
    args = parser.parse_args()
    src = args.kmd / 'src'
    msm = (src / 'msm.c').read_text(encoding='utf-8')
    start = msm.index('typedef struct {', msm.index('/* Fence numbers are global'))
    end = msm.index('static VOID MsmSleepUs', start)
    with tempfile.TemporaryDirectory() as tmp:
        test, exe = Path(tmp) / 'fault.c', Path(tmp) / 'fault.exe'
        present = msm[msm.index('static ULONG MsmReadPresentFence'):msm.index('/* Lazy KernelVa')]
        functions = []
        for signature in ('static A740_BO_VMA *BoFindVmaLocked(', 'static BOOLEAN OwnHasAnyProcessLocked(',
                          'static BOOLEAN BoWaitInFlightLocked(', 'static BOOLEAN BoDetachAsVmaLocked(',
                          'static BOOLEAN BoHasEvictableStorageLocked(',
                          'static BOOLEAN BoCanEvictLocked(', 'VOID MsmLogFaultVma('):
            pos = msm.index(signature)
            functions.append(msm[pos:msm.index('\n}', pos) + 2] + '\n')
        test.write_text(STUBS + msm[start:end] + present + ''.join(functions) + CASES, encoding='utf-8')
        flags = ['-fsanitize=address,undefined'] if args.sanitize else []
        subprocess.run([args.cc, '-O1', '-Wall', '-Wextra', '-Werror', *flags,
                        '-I', src, test, src / 'a740_sched.c', '-o', exe], check=True)
        subprocess.run([exe], check=True, timeout=15)


if __name__ == '__main__':
    main()
