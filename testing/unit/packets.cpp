#include <gtest/gtest.h>

#include <stdexcept>
#include <string>

#include "hardware/cooler.hh"

import StrixLcd.Utils.Packets;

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
