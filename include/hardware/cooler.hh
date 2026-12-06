#pragma once

#include <array>
#include <cstdint>
#include <string>

namespace StrixLcd::Hardware {
  using TReport = std::array<uint8_t, 65>;

  struct SSensorText {
    std::string name;
    std::string value;
    std::string unit;
    uint8_t slot = 0;
  };
}
