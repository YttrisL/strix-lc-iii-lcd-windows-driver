#pragma once

namespace StrixLcd::Hardware {
  using TNvmlDevice = void*;
  using TNvmlInit = int (*) ();
  using TNvmlDeviceByIndex = int (*) (unsigned int, TNvmlDevice*);
  using TNvmlTemperature = int (*) (TNvmlDevice, int, unsigned int*);
}
