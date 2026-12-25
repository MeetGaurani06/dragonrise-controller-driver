# Third-party notices

This project is an independent implementation, but it relies on published work by others.

## DsHidMini

The Xbox One style HID report descriptor in `driver/pad.h` (the byte values Windows' `xinputhid.sys` expects)
and the matching report layout were taken from [DsHidMini](https://github.com/nefarius/DsHidMini),
which is licensed as follows:

```
BSD 3-Clause License

Copyright (c) 2020-2026, Benjamin Höglinger-Stelzer
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Linux `hid-dr` driver

The rumble command bytes for this chip (`0x51`, `0xFA 0xFE`, `0xF3`) were first documented by the
[Linux `hid-dr` driver](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-dr.c).
Only the protocol facts were used. No code was copied.

## ViGEmBus

The first version, in `legacy/`, talks to the [ViGEmBus](https://github.com/nefarius/ViGEmBus) driver through its
control interface. ViGEmBus is not included here, and the native driver does not use it.

## Trademarks

Xbox, Windows and XInput are trademarks of Microsoft. PlayStation is a trademark of Sony. This project is not
affiliated with, or endorsed by, Microsoft, Sony, DragonRise or any controller manufacturer.
