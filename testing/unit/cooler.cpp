#include <gtest/gtest.h>

#include <format>

#include "hardware/cooler.hh"

import StrixLcd.Hardware.Cooler;
import StrixLcd.Hardware.Hwmon;

using StrixLcd::Hardware::Cooler;
using StrixLcd::Hardware::Hwmon;

TEST(Cooler, ShowsRealTemperatureOnDevice) {
  if (!Cooler::FindDevice()) GTEST_SKIP() << "cooler not connected";

  const double celsius = Hwmon::ReadCelsius(Hwmon::FindCpuSensor());
  EXPECT_NO_THROW(Cooler::ShowSensor({ .name = "CPU", .value = std::format("{:.1f}", celsius), .unit = "°C" }));
  Cooler::Close();
}
