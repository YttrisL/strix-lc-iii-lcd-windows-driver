#include <gtest/gtest.h>

#include <ctime>
#include <stdexcept>
#include <string>

#include "config.hh"
#include "hardware/cooler.hh"

import StrixLcd.Utils.Packets;

using StrixLcd::EMode;
using StrixLcd::SConfig;
using StrixLcd::Hardware::SSensorText;
using StrixLcd::Hardware::TReport;
using StrixLcd::Utils::Packets;

namespace {
  TReport FromHex (const std::string& hex) {
    TReport report {};
    for (size_t index = 0; index < hex.size() / 2; ++index) {
      report[index] = static_cast<uint8_t>(std::stoi(hex.substr(index * 2, 2), nullptr, 16));
    }

    return report;
  }
}

TEST(Packets, SensorTextMatchesArmouryCrateCapture) {
  const TReport captured = FromHex("ec5f000043505520436f72652030" + std::string(16, '0') + "332e353933e38e93");
  EXPECT_EQ(Packets::SensorText({ .name = "CPU Core 0", .value = "3.593", .unit = "㎓" }), captured);
}

TEST(Packets, SecondSlotSensorTextMatchesCapture) {
  const TReport captured = FromHex("ec5f0001436f72652023310000000000000000000000332e353932e38e93");
  EXPECT_EQ(Packets::SensorText({ .name = "Core #1", .value = "3.592", .unit = "㎓", .slot = 1 }), captured);
}

TEST(Packets, StatusRequestMatchesCapture) {
  EXPECT_EQ(Packets::StatusRequest(), FromHex("ec99"));
}

TEST(Packets, CelsiusUnitIsEncodedAsUtf8) {
  const TReport report = Packets::SensorText({ .name = "CPU", .value = "71.8", .unit = "°C" });
  EXPECT_EQ(std::string(report.begin() + 22, report.begin() + 29), "71.8\xC2\xB0" "C");
}

TEST(Packets, NameLongerThanFieldIsRejected) {
  EXPECT_THROW(Packets::SensorText({ .name = std::string(19, 'X'), .value = "1", .unit = "C" }), std::length_error);
}

TEST(Packets, TextOverflowingReportIsRejected) {
  EXPECT_NO_THROW(Packets::SensorText({ .name = "CPU", .value = std::string(40, '9'), .unit = "°C" }));
  EXPECT_THROW(Packets::SensorText({ .name = "CPU", .value = std::string(41, '9'), .unit = "°C" }), std::length_error);
}

TEST(Packets, SettingsRequestMatchesCapture) {
  EXPECT_EQ(Packets::SettingsRequest(), FromHex("ecdc"));
}

TEST(Packets, ClockMatchesCapture) {
  std::tm sunday {};
  sunday.tm_sec = 25;
  sunday.tm_min = 35;
  sunday.tm_hour = 3;
  sunday.tm_mday = 6;
  sunday.tm_mon = 11;
  sunday.tm_wday = 0;
  EXPECT_EQ(Packets::Clock(sunday), FromHex("ec11c612060700033525"));
}

TEST(Packets, DefaultStyleMatchesCapture) {
  EXPECT_EQ(Packets::Style(SConfig {}), FromHex("ec5e000000000201ffffff00ffffff01ffffff00ffffff01ffffff00ffffff"));
}

TEST(Packets, ColoredTitleStyleMatchesCapture) {
  SConfig config;
  config.style.titleColor = "#00ff00";
  EXPECT_EQ(Packets::Style(config), FromHex("ec5e00000000020100ff0000ffffff0100ff0000ffffff0100ff0000ffffff"));
}

TEST(Packets, DualSensorStyleMatchesCapture) {
  SConfig config;
  config.background = 0;
  config.sensors.push_back({ .label = "GPU" });
  config.style.titleColor = "#57c2fe";
  EXPECT_EQ(Packets::Style(config), FromHex("ec5e00000100000157c2fe00ffffff0157c2fe00ffffff0157c2fe00ffffff"));
}

TEST(Packets, DisplayModesMatchCaptures) {
  SConfig config;
  EXPECT_EQ(Packets::Display(config), FromHex("ec5d0001210002000005"));

  config.mode = EMode::Animation;
  EXPECT_EQ(Packets::Display(config), FromHex("ec5d0001140000000001"));

  config.mode = EMode::Clock;
  EXPECT_EQ(Packets::Display(config), FromHex("ec5d0001220000000005"));

  config.clockFace = 3;
  EXPECT_EQ(Packets::Display(config), FromHex("ec5d0001080101000005"));
}

TEST(Packets, FinishDependsOnMode) {
  EXPECT_EQ(Packets::Finish(EMode::Monitor), FromHex("ec511f"));
  EXPECT_EQ(Packets::Finish(EMode::Animation), FromHex("ec5114"));
}

TEST(Packets, SettingsKeepUnknownBytesAndWriteRotationAndBrightness) {
  SConfig config;
  config.rotation = 90;
  config.brightness = 30;
  EXPECT_EQ(Packets::Settings(FromHex("ec5c00b4003200000032080001000032080001"), config), FromHex("ec5c015a001e0000001e08000100001e080001"));
}
