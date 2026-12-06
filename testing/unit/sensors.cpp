#include <gtest/gtest.h>

#include <stdexcept>

#include "config.hh"

import StrixLcd.Core.Sensors;

using StrixLcd::ESource;
using StrixLcd::Core::Sensors;

namespace {
  void ExpectPlausible (double celsius) {
    EXPECT_GT(celsius, 0.0);
    EXPECT_LT(celsius, 110.0);
  }
}

TEST(Sensors, ReadsRealCpuTemperature) {
  ExpectPlausible(Sensors::ReadCelsius(ESource::Cpu));
}

TEST(Sensors, ReadsRealNvmeTemperature) {
  ExpectPlausible(Sensors::ReadCelsius(ESource::Nvme));
}

TEST(Sensors, ReadsRealGpuTemperature) {
  double celsius = 0.0;
  try {
    celsius = Sensors::ReadCelsius(ESource::Gpu);
  } catch (const std::runtime_error& error) {
    GTEST_SKIP() << error.what();
  }

  ExpectPlausible(celsius);
}
