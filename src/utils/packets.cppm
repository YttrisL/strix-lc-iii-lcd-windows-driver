module;

#include <algorithm>
#include <array>
#include <charconv>
#include <cstddef>
#include <cstdint>
#include <ctime>
#include <stdexcept>
#include <string_view>
#include <utility>

#include "config.hh"
#include "hardware/cooler.hh"

export module StrixLcd.Utils.Packets;

import StrixLcd.Consts.Protocol;

export namespace StrixLcd::Utils {
  class Packets {
    private: static constexpr size_t Argument_Offset = 2;
    private: static constexpr size_t Slot_Offset = 3;
    private: static constexpr size_t Value_Offset = Consts::Protocol::SENSOR_NAME_OFFSET + Consts::Protocol::SENSOR_NAME_SIZE;
    private: static constexpr size_t Clock_Offset = 3;
    private: static constexpr size_t Layout_Offset = 4;
    private: static constexpr size_t Background_Offset = 6;
    private: static constexpr size_t Style_Offset = 7;
    private: static constexpr size_t Style_Block_Size = 8;
    private: static constexpr size_t Display_Tag_Offset = 3;
    private: static constexpr size_t Scene_Offset = 4;
    private: static constexpr size_t Duration_Offset = 9;
    private: static constexpr size_t Rotation_Offset = 3;
    private: static constexpr std::array<size_t, 3> Brightness_Offsets { 5, 9, 15 };
    private: static constexpr int Iso_Sunday = 7;

    public: static Hardware::TReport StatusRequest () {
      return Build(Consts::Protocol::CMD_STATUS);
    }

    public: static Hardware::TReport SettingsRequest () {
      return Build(Consts::Protocol::CMD_SETTINGS | Consts::Protocol::READ_FLAG);
    }

    public: static Hardware::TReport SensorText (const Hardware::SSensorText& text) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_SENSOR_TEXT);
      const size_t unitOffset = Value_Offset + text.value.size();
      if (text.name.size() > Consts::Protocol::SENSOR_NAME_SIZE || unitOffset + text.unit.size() > report.size()) {
        throw std::length_error("sensor text does not fit in a report");
      }

      report[Slot_Offset] = text.slot;
      Write(report, Consts::Protocol::SENSOR_NAME_OFFSET, text.name);
      Write(report, Value_Offset, text.value);
      Write(report, unitOffset, text.unit);
      return report;
    }

    public: static Hardware::TReport Clock (const std::tm& time) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_CLOCK);
      report[Argument_Offset] = Consts::Protocol::CLOCK_TAG;

      const std::array fields { time.tm_mon + 1, time.tm_mday, time.tm_wday == 0 ? Iso_Sunday : time.tm_wday, 0, time.tm_hour, time.tm_min, time.tm_sec };
      for (size_t index = 0; index < fields.size(); ++index) report[Clock_Offset + index] = DecimalAsHex(fields[index]);
      return report;
    }

    public: static Hardware::TReport Style (const SConfig& config) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_STYLE);
      report[Layout_Offset] = config.sensors.size() > 1 ? 1 : 0;
      report[Background_Offset] = static_cast<uint8_t>(config.background);

      for (size_t block = 0; block < Consts::Protocol::STYLE_BLOCKS; ++block) {
        const size_t offset = Style_Offset + block * Style_Block_Size;
        report[offset] = static_cast<uint8_t>(config.style.titleFont);
        WriteColor(report, offset + 1, config.style.titleColor);
        report[offset + 4] = static_cast<uint8_t>(config.style.valueFont);
        WriteColor(report, offset + 5, config.style.valueColor);
      }

      return report;
    }

    public: static Hardware::TReport Display (const SConfig& config) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_DISPLAY);
      report[Display_Tag_Offset] = Consts::Protocol::DISPLAY_TAG;
      std::ranges::copy(Scene(config), report.begin() + Scene_Offset);
      report[Duration_Offset] = config.mode == EMode::Animation ? Consts::Protocol::ANIMATION_DURATION : Consts::Protocol::STATIC_DURATION;
      return report;
    }

    public: static Hardware::TReport Finish (EMode mode) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_FINISH);
      report[Argument_Offset] = mode == EMode::Animation ? Consts::Protocol::FINISH_ANIMATION : Consts::Protocol::FINISH_STATIC;
      return report;
    }

    public: static Hardware::TReport Settings (const Hardware::TReport& current, const SConfig& config) {
      Hardware::TReport report = current;
      report[Argument_Offset] = Consts::Protocol::WRITE_FLAG;
      report[Rotation_Offset] = static_cast<uint8_t>(config.rotation & 0xFF);
      report[Rotation_Offset + 1] = static_cast<uint8_t>(config.rotation >> 8);
      for (const size_t offset : Brightness_Offsets) report[offset] = static_cast<uint8_t>(config.brightness);
      return report;
    }

    private: static std::array<uint8_t, 3> Scene (const SConfig& config) {
      switch (config.mode) {
        case EMode::Monitor:   return { Consts::Protocol::MODE_MONITOR, 0x00, static_cast<uint8_t>(config.background) };
        case EMode::Clock:     return Consts::Protocol::CLOCK_FACES[static_cast<size_t>(config.clockFace)];
        case EMode::Animation: return { Consts::Protocol::MODE_ANIMATION, 0x00, 0x00 };
      }

      std::unreachable();
    }

    private: static Hardware::TReport Build (uint8_t command) {
      Hardware::TReport report {};
      report[0] = Consts::Protocol::REPORT_ID;
      report[1] = command;
      return report;
    }

    private: static void Write (Hardware::TReport& report, size_t offset, std::string_view text) {
      std::ranges::copy(text, report.begin() + static_cast<std::ptrdiff_t>(offset));
    }

    private: static void WriteColor (Hardware::TReport& report, size_t offset, std::string_view hex) {
      for (size_t channel = 0; channel < 3; ++channel) {
        const char* digits = hex.data() + 1 + channel * 2;
        std::from_chars(digits, digits + 2, report[offset + channel], 16);
      }
    }

    private: static uint8_t DecimalAsHex (int value) {
      return static_cast<uint8_t>((value / 10) << 4 | value % 10);
    }
  };
}
