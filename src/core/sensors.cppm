module;

#include <filesystem>
#include <string_view>
#include <unordered_map>
#include <utility>

#include "config.hh"

export module StrixLcd.Core.Sensors;

import StrixLcd.Hardware.Hwmon;
import StrixLcd.Hardware.Nvidia;

export namespace StrixLcd::Core {
  class Sensors {
    private: static constexpr std::string_view Cpu_Driver = "k10temp";
    private: static constexpr std::string_view Nvme_Driver = "nvme";

    private: static inline std::unordered_map<std::string_view, std::filesystem::path> inputs;

    public: static double ReadCelsius (ESource source) {
      switch (source) {
        case ESource::Cpu:  return ReadHwmon(Cpu_Driver);
        case ESource::Gpu:  return Hardware::Nvidia::ReadCelsius();
        case ESource::Nvme: return ReadHwmon(Nvme_Driver);
      }

      std::unreachable();
    }

    private: static double ReadHwmon (std::string_view driver) {
      auto input = inputs.find(driver);
      if (input == inputs.end()) input = inputs.emplace(driver, Hardware::Hwmon::Find(driver)).first;
      return Hardware::Hwmon::ReadCelsius(input->second);
    }
  };
}
