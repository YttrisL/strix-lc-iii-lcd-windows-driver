module;

#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <stdexcept>
#include <string_view>

#include "hardware/cooler.hh"

export module StrixLcd.Utils.Packets;

import StrixLcd.Consts.Protocol;

export namespace StrixLcd::Utils {
  class Packets {
    private: static constexpr size_t Value_Offset = Consts::Protocol::SENSOR_NAME_OFFSET + Consts::Protocol::SENSOR_NAME_SIZE;

    public: static Hardware::TReport StatusRequest () {
      return Build(Consts::Protocol::CMD_STATUS);
    }

    public: static Hardware::TReport SensorText (const Hardware::SSensorText& text) {
      Hardware::TReport report = Build(Consts::Protocol::CMD_SENSOR_TEXT);
      const size_t unitOffset = Value_Offset + text.value.size();
      if (text.name.size() > Consts::Protocol::SENSOR_NAME_SIZE || unitOffset + text.unit.size() > report.size()) {
        throw std::length_error("sensor text does not fit in a report");
      }

      Write(report, Consts::Protocol::SENSOR_NAME_OFFSET, text.name);
      Write(report, Value_Offset, text.value);
      Write(report, unitOffset, text.unit);
      return report;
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
  };
}
