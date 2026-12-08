# Runs once at power-up. Adds a second serial port ("data") that UltiMacro talks to,
# alongside the default keyboard + mouse HID devices and the CircuitPython console.
import usb_cdc

usb_cdc.enable(console=True, data=True)
