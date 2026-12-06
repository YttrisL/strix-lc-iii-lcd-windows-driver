module;

#include <cstddef>
#include <cstdint>
#include <format>
#include <optional>
#include <stdexcept>
#include <string>
#include <system_error>
#include <thread>

#include "config.hh"
#include "global/logger.hh"
#include "hardware/cooler.hh"

export module StrixLcd.Core.Daemon;

import StrixLcd.Config;
import StrixLcd.Consts.Display;
import StrixLcd.Core.Sensors;
import StrixLcd.Hardware.Cooler;

export namespace StrixLcd::Core {
  class Daemon {
    private: static inline bool applied = false;
    private: static inline std::optional<bool> connected;
    private: static inline std::string sensorError;

    public: static void Run () {
      for (;;) {
        Tick();
        std::this_thread::sleep_for(Consts::Display::UPDATE_INTERVAL);
      }
    }

    private: static void Tick () {
      if (Config::Refresh()) applied = false;

      try {
        if (!applied) Hardware::Cooler::Apply(Config::Current);
        applied = true;
        Update();
        if (connected != true) Logger::Info(ELogDomain::Hardware, "updating cooler every {}", Consts::Display::UPDATE_INTERVAL);
        connected = true;
      } catch (const std::system_error& error) {
        applied = false;
        if (connected != false) Logger::Warn(ELogDomain::Hardware, "cooler unavailable: {}", error.what());
        connected = false;
      }
    }

    private: static void Update () {
      if (Config::Current.mode != EMode::Monitor) return Hardware::Cooler::Ping();

      for (size_t slot = 0; slot < Config::Current.sensors.size(); ++slot) {
        const SSensorSlot& sensor = Config::Current.sensors[slot];
        Hardware::Cooler::ShowSensor({
          .name = sensor.label,
          .value = Value(sensor.source),
          .unit = std::string(Consts::Display::SENSOR_UNIT),
          .slot = static_cast<uint8_t>(slot)
        });
      }
    }

    private: static std::string Value (ESource source) {
      try {
        return std::format("{:.1f}", Sensors::ReadCelsius(source));
      } catch (const std::runtime_error& error) {
        if (sensorError != error.what()) Logger::Warn(ELogDomain::Hardware, "sensor unavailable: {}", error.what());
        sensorError = error.what();
        return std::string(Consts::Display::UNAVAILABLE_VALUE);
      }
    }
  };
}
