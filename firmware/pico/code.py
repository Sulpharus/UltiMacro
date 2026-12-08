# UltiMacro HID bridge for Raspberry Pi Pico (CircuitPython 9+, no extra libraries).
# The Pico enumerates as an ordinary USB keyboard and mouse; UltiMacro sends it text
# commands over the data serial port and it turns them into HID reports.
#
#   P                        -> ULTIMACRO 1
#   K mod k1 k2 k3 k4 k5 k6  -> OK    hex bytes: modifier bits + up to six key usages
#   M buttons dx dy wheel    -> OK    decimal: button bits + signed relative motion
import usb_cdc
import usb_hid

serial = usb_cdc.data
keyboard = mouse = None
for device in usb_hid.devices:
    if device.usage_page == 0x01 and device.usage == 0x06:
        keyboard = device
    elif device.usage_page == 0x01 and device.usage == 0x02:
        mouse = device


def handle(line):
    parts = line.split()
    if not parts:
        return None
    command = parts[0]
    if command == b"P":
        return b"ULTIMACRO 1"
    if command == b"K":
        values = [int(p, 16) for p in parts[1:8]]
        report = bytearray(8)
        report[0] = values[0]
        for i, usage in enumerate(values[1:7]):
            report[2 + i] = usage
        keyboard.send_report(report)
        return b"OK"
    if command == b"M":
        buttons, dx, dy, wheel = [int(p) for p in parts[1:5]]
        mouse.send_report(bytes([buttons & 0xFF, dx & 0xFF, dy & 0xFF, wheel & 0xFF]))
        return b"OK"
    return b"ERR unknown command"


buffer = b""
while True:
    waiting = serial.in_waiting
    if not waiting:
        continue
    buffer += serial.read(waiting)
    while b"\n" in buffer:
        line, buffer = buffer.split(b"\n", 1)
        try:
            reply = handle(line)
        except Exception as error:  # malformed command: report it, keep serving
            reply = b"ERR " + str(error).encode()
        if reply:
            serial.write(reply + b"\n")
