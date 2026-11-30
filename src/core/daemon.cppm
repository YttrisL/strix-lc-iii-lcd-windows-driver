module;

#include <filesystem>
#include <format>
#include <optional>
#include <string>
#include <system_error>
#include <thread>

#include "global/logger.hh"
#include "hardware/cooler.hh"

export module StrixLcd.Core.Daemon;

import StrixLcd.Consts.Display;
import StrixLcd.Hardware.Cooler;
import StrixLcd.Hardware.Hwmon;

export namespace StrixLcd::Core {
  class Daemon {
    private: static inline std::filesystem::path sensor;
    private: static inline std::optional<bool> connected;

    public: static void Run () {
      sensor = Hardware::Hwmon::FindCpuSensor();
      for (;;) {
        Tick();
        std::this_thread::sleep_for(Consts::Display::UPDATE_INTERVAL);
      }
    }

    private: static void Tick () {
      const Hardware::SSensorText text {
        .name = std::string(Consts::Display::SENSOR_LABEL),
        .value = std::format("{:.1f}", Hardware::Hwmon::ReadCelsius(sensor)),
        .unit = std::string(Consts::Display::SENSOR_UNIT)
      };

      try {
        Hardware::Cooler::ShowSensor(text);
        if (connected != true) Logger::Info(ELogDomain::Hardware, "updating cooler every {}", Consts::Display::UPDATE_INTERVAL);
        connected = true;
      } catch (const std::system_error& error) {
        if (connected != false) Logger::Warn(ELogDomain::Hardware, "cooler unavailable: {}", error.what());
        connected = false;
      }
    }
  };
}
