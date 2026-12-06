#include <gtest/gtest.h>

#include <format>

#include "config.hh"
#include "hardware/cooler.hh"

import StrixLcd.Config;
import StrixLcd.Core.Sensors;
import StrixLcd.Hardware.Cooler;

using StrixLcd::Config;
using StrixLcd::ESource;
using StrixLcd::Core::Sensors;
using StrixLcd::Hardware::Cooler;

TEST(Cooler, AppliesUserConfigAndShowsTemperatureOnDevice) {
  if (!Cooler::FindDevice()) GTEST_SKIP() << "cooler not connected";

  Config::Initialize();
  EXPECT_NO_THROW(Cooler::Apply(Config::Current));
  EXPECT_NO_THROW(Cooler::ShowSensor({ .name = "CPU", .value = std::format("{:.1f}", Sensors::ReadCelsius(ESource::Cpu)), .unit = "°C" }));
  Cooler::Close();
}
