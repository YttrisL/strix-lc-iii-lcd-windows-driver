#include <gtest/gtest.h>

#include <filesystem>
#include <fstream>
#include <stdexcept>
#include <string>

import StrixLcd.Hardware.Hwmon;

using StrixLcd::Hardware::Hwmon;

namespace {
  class FakeHwmon : public testing::Test {
    protected: std::filesystem::path root = std::filesystem::path(testing::TempDir()) / "strix-lcd-hwmon";

    protected: void SetUp () override {
      std::filesystem::remove_all(root);
      std::filesystem::create_directories(root);
    }

    protected: void TearDown () override {
      std::filesystem::remove_all(root);
    }

    protected: void Add (const std::string& entry, const std::string& driver, const std::string& millidegrees) {
      std::filesystem::create_directories(root / entry);
      std::ofstream(root / entry / "name") << driver << '\n';
      std::ofstream(root / entry / "temp1_input") << millidegrees << '\n';
    }
  };
}

TEST_F(FakeHwmon, FindsK10tempAmongOtherSensors) {
  Add("hwmon0", "nvme", "35900");
  Add("hwmon1", "k10temp", "71750");
  Add("hwmon2", "nct6798", "37000");

  const auto sensor = Hwmon::FindCpuSensor(root);
  EXPECT_EQ(sensor, root / "hwmon1" / "temp1_input");
  EXPECT_DOUBLE_EQ(Hwmon::ReadCelsius(sensor), 71.75);
}

TEST_F(FakeHwmon, MissingK10tempFailsFast) {
  Add("hwmon0", "nvme", "35900");
  EXPECT_THROW(Hwmon::FindCpuSensor(root), std::runtime_error);
}

TEST(Hwmon, ReadsRealCpuSensor) {
  const double celsius = Hwmon::ReadCelsius(Hwmon::FindCpuSensor());
  EXPECT_GT(celsius, 0.0);
  EXPECT_LT(celsius, 110.0);
}
