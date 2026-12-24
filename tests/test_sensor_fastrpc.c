/* The pinned QcomSensors test predates SID-tagged addresses and the heap arguments. */
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "qcom_fastrpc_proto.h"

int main(void) {
    _Static_assert(sizeof(QCOM_FASTRPC_MSG) == 40, "message ABI");
    _Static_assert(sizeof(QCOM_FASTRPC_INVOKE_RSP) == 12, "reply ABI");
    _Static_assert(sizeof(QCOM_FASTRPC_REMOTE_BUF) == 16, "remote buffer ABI");
    _Static_assert(sizeof(QCOM_FASTRPC_INVOKE_BUF) == 8, "invoke buffer ABI");
    _Static_assert(sizeof(QCOM_FASTRPC_PHY_PAGE) == 16, "page ABI");
    _Alignas(8) uint8_t page[4096];
    QCOM_FASTRPC_MSG msg;
    assert(qcom_fastrpc_build_attach_sns(page, 0x90000000ULL, 1, 100, &msg) == 0);
    assert(msg.handle == QCOM_FASTRPC_INIT_HANDLE && msg.sc == 0x00010000U);
    assert(msg.ctx == 0x10002 && msg.addr == 0x390000000ULL && msg.size == sizeof(page));
    for (unsigned heap = 0; heap <= 1; ++heap) {
        uint64_t base = heap ? 0x91000000ULL : 0, size = heap ? 0x100000 : 0;
        assert(qcom_fastrpc_build_create_static(page, 0x90001000ULL, 2, 101, "sensorspd", base, size, &msg) == 0);
        assert(msg.handle == QCOM_FASTRPC_INIT_HANDLE && msg.sc == 0x08030000U);
        assert(msg.ctx == 0x20001 && msg.addr == 0x390001000ULL && msg.size == sizeof(page));
        QCOM_FASTRPC_REMOTE_BUF buffers[3];
        memcpy(buffers, page, sizeof(buffers));
        QCOM_FASTRPC_STATIC_INBUF args;
        QCOM_FASTRPC_PHY_PAGE region;
        assert(buffers[0].len == sizeof(args) && buffers[0].pv <= sizeof(page) - sizeof(args));
        assert(buffers[1].len == sizeof("sensorspd") && buffers[1].pv <= sizeof(page) - sizeof("sensorspd"));
        assert(buffers[2].len == sizeof(region) && buffers[2].pv <= sizeof(page) - sizeof(region));
        memcpy(&args, page + buffers[0].pv, sizeof(args));
        memcpy(&region, page + buffers[2].pv, sizeof(region));
        assert(args.client_id == 101 && args.pageslen == heap && args.namelen == sizeof("sensorspd"));
        assert(!memcmp(page + buffers[1].pv, "sensorspd", sizeof("sensorspd")));
        assert(region.addr == base && region.size == size);
    }
    QCOM_FASTRPC_INVOKE_RSP reply = {0x10002, -1};
    uint64_t ctx = 0;
    int32_t rc = 0;
    assert(qcom_fastrpc_parse_rsp((const uint8_t *)&reply, sizeof(reply), &ctx, &rc) == 0);
    assert(ctx == reply.ctx && rc == -1);
    puts("PASS FastRPC sensor attach, static heap descriptors and reply");
    return 0;
}
