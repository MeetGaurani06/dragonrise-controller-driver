// padtest.c: exposes the driver's pure logic as a DLL so NativeTest.cs can compare it with the app's code.
#include "pad.h"
#define X __declspec(dllexport)
X int Level(int s, int w, int p) { return PadLevel(s, w, p); }
X void Motors(int s, int w, int p, u8 *m, u8 *b) { PadMotors(s, w, p, m, b); }
X void Translate(const u8 *raw, u8 *out) { PadTranslate(raw, out); }
X int Rumble(const u8 *r, unsigned n, u8 *s, u8 *w, unsigned *ms) { return PadParseRumble(r, n, s, w, ms); }
X int Descriptor(const u8 **d) { *d = PadDescriptor; return sizeof(PadDescriptor); }
