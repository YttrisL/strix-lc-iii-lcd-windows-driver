#pragma once

#include <nlohmann/json.hpp>

#include "config.hh"

namespace StrixLcd {
  NLOHMANN_JSON_SERIALIZE_ENUM(EMode, {
    { EMode::Monitor, "monitor" },
    { EMode::Clock, "clock" },
    { EMode::Animation, "animation" }
  })

  NLOHMANN_JSON_SERIALIZE_ENUM(ESource, {
    { ESource::Cpu, "cpu" },
    { ESource::Gpu, "gpu" },
    { ESource::Nvme, "nvme" }
  })

  NLOHMANN_DEFINE_TYPE_NON_INTRUSIVE_WITH_DEFAULT(SStyle, titleColor, titleFont, valueColor, valueFont)
  NLOHMANN_DEFINE_TYPE_NON_INTRUSIVE_WITH_DEFAULT(SSensorSlot, label, source)
  NLOHMANN_DEFINE_TYPE_NON_INTRUSIVE_WITH_DEFAULT(SConfig, mode, clockFace, background, brightness, rotation, sensors, style)
}
