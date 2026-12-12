// macOS trackpad gestures for Unity: pinch (magnify), rotate and scroll with the "precise" flag.
// Unity's macOS player handles scrollWheel: but not magnifyWithEvent:/rotateWithEvent:, so those
// events never reach C#. A local NSEvent monitor sees every event sent to the app and returns it
// unchanged; we only accumulate sums that the game polls once per frame.
// Build: tools/build_native_mac.sh
#import <Cocoa/Cocoa.h>

static id g_monitor = nil;
static double g_magnify, g_rotate, g_scrollX, g_scrollY;
static int g_precise;

static void install(void)
{
    if (g_monitor) return;
    NSEventMask mask = NSEventMaskMagnify | NSEventMaskRotate | NSEventMaskScrollWheel;
    g_monitor = [NSEvent addLocalMonitorForEventsMatchingMask:mask handler:^NSEvent *(NSEvent *e) {
        switch (e.type) {
            case NSEventTypeMagnify: g_magnify += e.magnification; break;
            case NSEventTypeRotate:  g_rotate += e.rotation; break;  // degrees, counter-clockwise positive
            case NSEventTypeScrollWheel:
                g_scrollX += e.scrollingDeltaX;
                g_scrollY += e.scrollingDeltaY;
                if (e.hasPreciseScrollingDeltas) g_precise = 1;
                break;
            default: break;
        }
        return e;
    }];
}

// Safe from any thread; the monitor itself must be installed on the main thread.
void HussarsGesturesStart(void)
{
    if ([NSThread isMainThread]) install();
    else dispatch_sync(dispatch_get_main_queue(), ^{ install(); });
}

void HussarsGesturesStop(void)
{
    if (g_monitor) { [NSEvent removeMonitor:g_monitor]; g_monitor = nil; }
}

// Returns what accumulated since the last call, then clears it. Returns 0 if not started.
int HussarsGesturesPoll(float *magnify, float *rotateDeg, float *scrollX, float *scrollY, int *precise)
{
    if (!g_monitor) return 0;
    *magnify = (float)g_magnify; *rotateDeg = (float)g_rotate;
    *scrollX = (float)g_scrollX; *scrollY = (float)g_scrollY;
    *precise = g_precise;
    g_magnify = g_rotate = g_scrollX = g_scrollY = 0; g_precise = 0;
    return 1;
}

// Pixels per point of the key window's content view (Retina player: 2). Scroll deltas are in points.
float HussarsGesturesPixelsPerPoint(int screenWidthPixels)
{
    NSView *v = NSApp.keyWindow.contentView;
    return (v && v.bounds.size.width > 0) ? (float)(screenWidthPixels / v.bounds.size.width) : 1.0f;
}
