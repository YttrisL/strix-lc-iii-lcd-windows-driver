#pragma once

#include <cstdint>
#include <string>
#include <vector>

namespace StrixLcd {
  enum class EMode   : uint8_t { Monitor, Clock, Animation };
  enum class ESource : uint8_t { Cpu, Gpu, Nvme };

  struct SStyle {
    std::string titleColor = "#ffffff";
    int titleFont = 1;
    std::string valueColor = "#ffffff";
    int valueFont = 0;
  };

  struct SSensorSlot {
    std::string label = "CPU";
    ESource source = ESource::Cpu;
  };

  struct SConfig {
    EMode mode = EMode::Monitor;
    int clockFace = 0;
    int background = 2;
    int brightness = 30;
    int rotation = 0;
    std::vector<SSensorSlot> sensors = { SSensorSlot {} };
    SStyle style {};
  };
}
