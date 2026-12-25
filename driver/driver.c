// driver.c: user-mode (UMDF 2) driver for the UCOM / DragonRise USB pad 0079:0006.
// Reads the pad over USB and exposes it through Windows' Virtual HID Framework as an Xbox One type gamepad,
// which Windows' own xinputhid.sys then offers to games as XInput. No kernel code of our own.
#define WIN32_NO_STATUS
#include <windows.h>
#undef WIN32_NO_STATUS
#include <ntstatus.h>
#include <initguid.h>
#include <wdf.h>
#include <usb.h>
#include <wdfusb.h>
#include <vhf.h>
#include "pad.h"
#include "public.h"

#ifndef USBD_CLIENT_CONTRACT_VERSION_602
#define USBD_CLIENT_CONTRACT_VERSION_602 0x602 // only defined in the kernel-mode usbdlib.h
#endif
#ifndef PLUGPLAY_REGKEY_DEVICE
#define PLUGPLAY_REGKEY_DEVICE 1
#endif

typedef struct {
    WDFUSBDEVICE usb;
    WDFUSBPIPE inPipe, outPipe;
    WDFIOTARGET vhfTarget;
    VHFHANDLE vhf;
    WDFWAITLOCK lock;       // guards everything below
    WDFWORKITEM work;
    WDFTIMER timer;
    BOOLEAN powered;
    u8 strong, weak;        // what the game asked for
    ULONGLONG expires;      // when that request runs out
    u8 sentMain, sentBoost; // what the pad was last told
    ULONGLONG sentAt;
    UCOM_STATE state;
} CTX;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(CTX, Ctx)

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD DeviceAdd;
EVT_WDF_DEVICE_PREPARE_HARDWARE PrepareHardware;
EVT_WDF_DEVICE_D0_ENTRY D0Entry;
EVT_WDF_DEVICE_D0_EXIT D0Exit;
EVT_WDF_DEVICE_SELF_MANAGED_IO_INIT IoInit;
EVT_WDF_DEVICE_SELF_MANAGED_IO_CLEANUP IoCleanup;
EVT_WDF_USB_READER_COMPLETION_ROUTINE OnPadReport;
EVT_WDF_USB_READERS_FAILED OnReadersFailed;
EVT_WDF_WORKITEM OnWork;
EVT_WDF_TIMER OnTimer;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL OnIoctl;
EVT_VHF_ASYNC_OPERATION OnRumble;

// Windows' HID class should swap the "VHF\" prefix for "HID\", giving the
// HID\VID_045E&PID_02FF&IG_00 name that xinputhid.inf matches. The other two keep VHF's own INF matching.
static WCHAR HardwareIds[] = L"VHF\\VID_045E&PID_02FF&IG_00\0VHF\\HID_DEVICE_SYSTEM_VHF\0HID_DEVICE_SYSTEM_VHF\0";
static DECLARE_CONST_UNICODE_STRING(PercentName, L"RumblePercent");

NTSTATUS DriverEntry(PDRIVER_OBJECT obj, PUNICODE_STRING path) {
    WDF_DRIVER_CONFIG c;
    WDF_DRIVER_CONFIG_INIT(&c, DeviceAdd);
    return WdfDriverCreate(obj, path, WDF_NO_OBJECT_ATTRIBUTES, &c, WDF_NO_HANDLE);
}

// ---- settings ----------------------------------------------------------------------------------

// The driver-wide key survives moving the pad to another USB port; the per-device key is the fallback.
static NTSTATUS OpenSettings(WDFDEVICE dev, int which, ACCESS_MASK access, WDFKEY *key) {
    return which == 0
        ? WdfDriverOpenParametersRegistryKey(WdfDeviceGetDriver(dev), access, WDF_NO_OBJECT_ATTRIBUTES, key)
        : WdfDeviceOpenRegistryKey(dev, PLUGPLAY_REGKEY_DEVICE | WDF_REGKEY_DEVICE_SUBKEY, access, WDF_NO_OBJECT_ATTRIBUTES, key);
}

static ULONG LoadPercent(WDFDEVICE dev) {
    int i; ULONG v;
    for (i = 0; i < 2; i++) {
        WDFKEY key;
        if (!NT_SUCCESS(OpenSettings(dev, i, KEY_READ, &key))) continue;
        NTSTATUS st = WdfRegistryQueryULong(key, &PercentName, &v);
        WdfRegistryClose(key);
        if (NT_SUCCESS(st) && v <= PAD_MAX_PERCENT) return v;
    }
    return 100;
}

static NTSTATUS SavePercent(WDFDEVICE dev, ULONG v) {
    int i; NTSTATUS st = STATUS_UNSUCCESSFUL;
    for (i = 0; i < 2 && !NT_SUCCESS(st); i++) {
        WDFKEY key;
        st = OpenSettings(dev, i, KEY_READ | KEY_SET_VALUE, &key);
        if (!NT_SUCCESS(st)) continue;
        st = WdfRegistryAssignULong(key, &PercentName, v);
        WdfRegistryClose(key);
    }
    return st;
}

// ---- rumble ------------------------------------------------------------------------------------

static NTSTATUS SendToPad(CTX *c, u8 b0, u8 b1, u8 b2, u8 b4) {
    u8 cmd[7] = { 0 };
    WDF_MEMORY_DESCRIPTOR mem;
    WDF_REQUEST_SEND_OPTIONS opt;
    cmd[0] = b0; cmd[1] = b1; cmd[2] = b2; cmd[4] = b4;
    WDF_MEMORY_DESCRIPTOR_INIT_BUFFER(&mem, cmd, sizeof(cmd));
    WDF_REQUEST_SEND_OPTIONS_INIT(&opt, WDF_REQUEST_SEND_OPTION_TIMEOUT);
    WDF_REQUEST_SEND_OPTIONS_SET_TIMEOUT(&opt, WDF_REL_TIMEOUT_IN_MS(200));
    if (c->outPipe) return WdfUsbTargetPipeWriteSynchronously(c->outPipe, NULL, &opt, &mem, NULL);
    WDF_USB_CONTROL_SETUP_PACKET p; // no interrupt OUT endpoint: HID SET_REPORT(output) instead
    WDF_USB_CONTROL_SETUP_PACKET_INIT_CLASS(&p, BmRequestHostToDevice, BmRequestToInterface, 0x09, 0x0200, 0);
    return WdfUsbTargetDeviceSendControlTransferSynchronously(c->usb, NULL, &opt, &p, &mem, NULL);
}

// Brings the pad's motors in line with the current request. Call with the lock held.
static void ApplyRumble(CTX *c) {
    u8 m, b; ULONGLONG now = GetTickCount64();
    if (!c->powered) return;
    if ((c->strong || c->weak) && now >= c->expires) c->strong = c->weak = 0;
    PadMotors(c->strong, c->weak, (int)c->state.Percent, &m, &b);
    if (m != c->sentMain || b != c->sentBoost || (m && now - c->sentAt >= 1000)) { // refresh while running
        NTSTATUS st = m ? SendToPad(c, 0x51, 0, b, m) : SendToPad(c, 0xF3, 0, 0, 0);
        if (m && NT_SUCCESS(st)) st = SendToPad(c, 0xFA, 0xFE, 0, 0);
        c->state.RumbleStatus = (ULONG)st;
        if (NT_SUCCESS(st)) { c->sentMain = m; c->sentBoost = b; c->sentAt = now; }
    }
    if (c->strong || c->weak || c->sentMain) WdfTimerStart(c->timer, WDF_REL_TIMEOUT_IN_MS(100)); // expiry, refresh, retry
}

static void RequestRumble(CTX *c, u8 strong, u8 weak, unsigned ms) {
    WdfWaitLockAcquire(c->lock, NULL);
    c->strong = strong; c->weak = weak; c->expires = GetTickCount64() + ms;
    WdfWaitLockRelease(c->lock);
    WdfWorkItemEnqueue(c->work); // USB writes happen off this thread; only the newest state is sent
}

VOID OnWork(WDFWORKITEM w) {
    CTX *c = Ctx(WdfWorkItemGetParentObject(w));
    WdfWaitLockAcquire(c->lock, NULL); ApplyRumble(c); WdfWaitLockRelease(c->lock);
}

VOID OnTimer(WDFTIMER t) { WdfWorkItemEnqueue(Ctx(WdfTimerGetParentObject(t))->work); }

VOID OnRumble(PVOID context, VHFOPERATIONHANDLE op, PVOID opContext, PHID_XFER_PACKET p) {
    CTX *c = (CTX *)context; u8 s, w; unsigned ms;
    UNREFERENCED_PARAMETER(opContext);
    if (p && p->reportBuffer && PadParseRumble(p->reportBuffer, p->reportBufferLen, &s, &w, &ms)) {
        RequestRumble(c, s, w, ms);
        VhfAsyncOperationComplete(op, STATUS_SUCCESS);
    } else VhfAsyncOperationComplete(op, STATUS_INVALID_PARAMETER);
}

// ---- input -------------------------------------------------------------------------------------

VOID OnPadReport(WDFUSBPIPE pipe, WDFMEMORY mem, size_t n, WDFCONTEXT context) {
    CTX *c = (CTX *)context; u8 out[PAD_REPORT_LEN]; HID_XFER_PACKET p;
    UNREFERENCED_PARAMETER(pipe);
    if (n < PAD_RAW_LEN - 1 || !c->vhf) return;
    PadTranslate((const u8 *)WdfMemoryGetBuffer(mem, NULL), out);
    p.reportBuffer = out; p.reportBufferLen = sizeof(out); p.reportId = 0;
    c->state.SubmitStatus = (ULONG)VhfReadReportSubmit(c->vhf, &p);
    c->state.Reports++;
}

BOOLEAN OnReadersFailed(WDFUSBPIPE pipe, NTSTATUS st, USBD_STATUS ust) {
    UNREFERENCED_PARAMETER(pipe); UNREFERENCED_PARAMETER(st); UNREFERENCED_PARAMETER(ust);
    return TRUE; // reset the pipe and carry on
}

// ---- settings window requests --------------------------------------------------------------------

VOID OnIoctl(WDFQUEUE q, WDFREQUEST r, size_t outLen, size_t inLen, ULONG code) {
    WDFDEVICE dev = WdfIoQueueGetDevice(q); CTX *c = Ctx(dev);
    NTSTATUS st = STATUS_INVALID_DEVICE_REQUEST; PVOID buf; size_t done = 0;
    UNREFERENCED_PARAMETER(outLen); UNREFERENCED_PARAMETER(inLen);
    switch (code) {
    case IOCTL_UCOM_GET_STATE:
        st = WdfRequestRetrieveOutputBuffer(r, sizeof(UCOM_STATE), &buf, NULL);
        if (NT_SUCCESS(st)) {
            WdfWaitLockAcquire(c->lock, NULL); memcpy(buf, &c->state, sizeof(UCOM_STATE)); WdfWaitLockRelease(c->lock);
            done = sizeof(UCOM_STATE);
        }
        break;
    case IOCTL_UCOM_SET_PERCENT:
        st = WdfRequestRetrieveInputBuffer(r, sizeof(ULONG), &buf, NULL);
        if (NT_SUCCESS(st)) {
            ULONG v = *(ULONG *)buf;
            if (v > PAD_MAX_PERCENT) { st = STATUS_INVALID_PARAMETER; break; }
            WdfWaitLockAcquire(c->lock, NULL); c->state.Percent = v; WdfWaitLockRelease(c->lock);
            WdfWorkItemEnqueue(c->work); // takes effect at once, even mid-rumble
            st = SavePercent(dev, v);
        }
        break;
    case IOCTL_UCOM_TEST_RUMBLE:
        st = WdfRequestRetrieveInputBuffer(r, 2, &buf, NULL);
        if (NT_SUCCESS(st)) RequestRumble(c, ((u8 *)buf)[0], ((u8 *)buf)[1], 1000);
        break;
    }
    WdfRequestCompleteWithInformation(r, st, done);
}

// ---- device lifetime ---------------------------------------------------------------------------

NTSTATUS DeviceAdd(WDFDRIVER drv, PWDFDEVICE_INIT init) {
    WDF_PNPPOWER_EVENT_CALLBACKS pnp; WDF_OBJECT_ATTRIBUTES a; WDF_IO_QUEUE_CONFIG q;
    WDF_WORKITEM_CONFIG w; WDF_TIMER_CONFIG t; WDFDEVICE dev; CTX *c; NTSTATUS st;
    UNREFERENCED_PARAMETER(drv);
    WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&pnp);
    pnp.EvtDevicePrepareHardware = PrepareHardware;
    pnp.EvtDeviceD0Entry = D0Entry; pnp.EvtDeviceD0Exit = D0Exit;
    pnp.EvtDeviceSelfManagedIoInit = IoInit; pnp.EvtDeviceSelfManagedIoCleanup = IoCleanup;
    WdfDeviceInitSetPnpPowerEventCallbacks(init, &pnp);
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&a, CTX);
    st = WdfDeviceCreate(&init, &a, &dev);
    if (!NT_SUCCESS(st)) return st;
    c = Ctx(dev);
    c->state.VhfStatus = c->state.SubmitStatus = (ULONG)STATUS_DEVICE_NOT_READY;
    c->state.Percent = LoadPercent(dev);

    WDF_OBJECT_ATTRIBUTES_INIT(&a); a.ParentObject = dev;
    st = WdfWaitLockCreate(&a, &c->lock);
    if (!NT_SUCCESS(st)) return st;
    WDF_WORKITEM_CONFIG_INIT(&w, OnWork); w.AutomaticSerialization = FALSE;
    st = WdfWorkItemCreate(&w, &a, &c->work);
    if (!NT_SUCCESS(st)) return st;
    WDF_TIMER_CONFIG_INIT(&t, OnTimer); t.AutomaticSerialization = FALSE;
    st = WdfTimerCreate(&t, &a, &c->timer);
    if (!NT_SUCCESS(st)) return st;
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&q, WdfIoQueueDispatchParallel);
    q.EvtIoDeviceControl = OnIoctl;
    st = WdfIoQueueCreate(dev, &q, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
    if (!NT_SUCCESS(st)) return st;
    return WdfDeviceCreateDeviceInterface(dev, &GUID_DEVINTERFACE_UCOM, NULL);
}

NTSTATUS PrepareHardware(WDFDEVICE dev, WDFCMRESLIST raw, WDFCMRESLIST translated) {
    CTX *c = Ctx(dev); WDF_USB_DEVICE_CREATE_CONFIG cc; WDF_USB_DEVICE_SELECT_CONFIG_PARAMS sel;
    WDF_USB_CONTINUOUS_READER_CONFIG rc; WDFUSBINTERFACE itf; NTSTATUS st; BYTE i;
    UNREFERENCED_PARAMETER(raw); UNREFERENCED_PARAMETER(translated);
    if (c->usb) return STATUS_SUCCESS; // already set up (resource rebalance)
    WDF_USB_DEVICE_CREATE_CONFIG_INIT(&cc, USBD_CLIENT_CONTRACT_VERSION_602);
    st = WdfUsbTargetDeviceCreateWithParameters(dev, &cc, WDF_NO_OBJECT_ATTRIBUTES, &c->usb);
    if (!NT_SUCCESS(st)) return st;
    WDF_USB_DEVICE_SELECT_CONFIG_PARAMS_INIT_SINGLE_INTERFACE(&sel);
    st = WdfUsbTargetDeviceSelectConfig(c->usb, WDF_NO_OBJECT_ATTRIBUTES, &sel);
    if (!NT_SUCCESS(st)) return st;
    itf = sel.Types.SingleInterface.ConfiguredUsbInterface;
    for (i = 0; i < WdfUsbInterfaceGetNumConfiguredPipes(itf); i++) {
        WDF_USB_PIPE_INFORMATION info; WDF_USB_PIPE_INFORMATION_INIT(&info);
        WDFUSBPIPE p = WdfUsbInterfaceGetConfiguredPipe(itf, i, &info);
        if (info.PipeType != WdfUsbPipeTypeInterrupt) continue;
        if (WdfUsbTargetPipeIsInEndpoint(p) && !c->inPipe) {
            c->inPipe = p;
            WDF_USB_CONTINUOUS_READER_CONFIG_INIT(&rc, OnPadReport, c, info.MaximumPacketSize);
            rc.EvtUsbTargetPipeReadersFailed = OnReadersFailed;
            st = WdfUsbTargetPipeConfigContinuousReader(p, &rc);
            if (!NT_SUCCESS(st)) return st;
        } else if (WdfUsbTargetPipeIsOutEndpoint(p) && !c->outPipe) c->outPipe = p;
    }
    c->state.HasOutPipe = c->outPipe != NULL;
    return c->inPipe ? STATUS_SUCCESS : STATUS_DEVICE_CONFIGURATION_ERROR;
}

NTSTATUS D0Entry(WDFDEVICE dev, WDF_POWER_DEVICE_STATE from) {
    CTX *c = Ctx(dev); NTSTATUS st;
    UNREFERENCED_PARAMETER(from);
    st = WdfIoTargetStart(WdfUsbTargetPipeGetIoTarget(c->inPipe));
    if (!NT_SUCCESS(st)) return st;
    WdfWaitLockAcquire(c->lock, NULL);
    c->powered = TRUE; c->sentMain = c->sentBoost = 0;
    WdfWaitLockRelease(c->lock);
    return st;
}

NTSTATUS D0Exit(WDFDEVICE dev, WDF_POWER_DEVICE_STATE to) {
    CTX *c = Ctx(dev);
    UNREFERENCED_PARAMETER(to);
    WdfWaitLockAcquire(c->lock, NULL);
    if (c->sentMain) (void)SendToPad(c, 0xF3, 0, 0, 0); // an unplugged pad just fails this quickly
    c->powered = FALSE; c->strong = c->weak = c->sentMain = c->sentBoost = 0;
    WdfWaitLockRelease(c->lock);
    WdfTimerStop(c->timer, FALSE);
    WdfIoTargetStop(WdfUsbTargetPipeGetIoTarget(c->inPipe), WdfIoTargetCancelSentIo);
    return STATUS_SUCCESS;
}

// Runs once, when the pad is fully started: create the virtual Xbox type gamepad.
NTSTATUS IoInit(WDFDEVICE dev) {
    CTX *c = Ctx(dev); WDF_OBJECT_ATTRIBUTES a; WDF_IO_TARGET_OPEN_PARAMS open; VHF_CONFIG v; VHFHANDLE h = NULL; NTSTATUS st;
    WDF_OBJECT_ATTRIBUTES_INIT(&a); a.ParentObject = dev;
    st = WdfIoTargetCreate(dev, &a, &c->vhfTarget);
    if (!NT_SUCCESS(st)) goto done;
    WDF_IO_TARGET_OPEN_PARAMS_INIT_OPEN_BY_FILE(&open, NULL);
    st = WdfIoTargetOpen(c->vhfTarget, &open);
    if (!NT_SUCCESS(st)) goto done;
    VHF_CONFIG_INIT(&v, WdfIoTargetWdmGetTargetFileHandle(c->vhfTarget), sizeof(PadDescriptor), (PUCHAR)PadDescriptor);
    v.VhfClientContext = c;
    v.VendorID = 0x045E; v.ProductID = 0x02FF; v.VersionNumber = 0x0100;
    v.HardwareIDs = HardwareIds; v.HardwareIDsLength = sizeof(HardwareIds); // includes the double terminator
    v.EvtVhfAsyncOperationWriteReport = OnRumble;
    st = VhfCreate(&v, &h);
    if (!NT_SUCCESS(st)) goto done;
    st = VhfStart(h);
    if (!NT_SUCCESS(st)) { VhfDelete(h, TRUE); goto done; }
    c->vhf = h;
done:
    c->state.VhfStatus = (ULONG)st;
    return STATUS_SUCCESS; // stay loaded on failure so the settings window can show the reason
}

VOID IoCleanup(WDFDEVICE dev) {
    CTX *c = Ctx(dev); VHFHANDLE h = c->vhf;
    c->vhf = NULL; // the reader is already stopped by D0Exit
    if (h) VhfDelete(h, TRUE);
    WdfTimerStop(c->timer, TRUE);
    WdfWorkItemFlush(c->work);
}
