module;

#include <algorithm>
#include <cctype>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <stdexcept>
#include <string>
#include <string_view>
#include <system_error>

#include <nlohmann/json.hpp>

#include "config.hh"
#include "global/logger.hh"
#include "schemas/parse.hh"

export module StrixLcd.Config;

import StrixLcd.Consts.Protocol;

export namespace StrixLcd {
  class Config {
    public: static inline SConfig Current {};

    private: static constexpr std::string_view Relative_Path = "strix-lcd/config.json";
    private: static constexpr size_t Color_Length = 7;
    private: static constexpr int Full_Turn = 360;
    private: static constexpr int Rotation_Step = 90;

    private: static inline std::filesystem::path file;
    private: static inline std::filesystem::file_time_type loadedAt {};

    public: static void Initialize (const std::filesystem::path& path = DefaultPath()) {
      file = path;
      loadedAt = {};
      Current = {};
      if (!std::filesystem::exists(file)) return Logger::Info(ELogDomain::Config, "{} not found, using defaults", file.string());

      try {
        Load();
      } catch (const std::invalid_argument& error) {
        Logger::Error(ELogDomain::Config, "invalid {}: {}", file.string(), error.what());
        std::exit(1);
      }
    }

    public: static bool Refresh () {
      std::error_code missing;
      const auto modified = std::filesystem::last_write_time(file, missing);
      if (missing) return Reset();
      if (modified == loadedAt) return false;

      try {
        Load();
        return true;
      } catch (const std::invalid_argument& error) {
        Logger::Warn(ELogDomain::Config, "keeping previous config, invalid {}: {}", file.string(), error.what());
        return false;
      }
    }

    public: static SConfig Parse (std::string_view raw) {
      SConfig config;
      try {
        config = nlohmann::json::parse(raw).get<SConfig>();
      } catch (const nlohmann::json::exception& error) {
        throw std::invalid_argument(error.what());
      }

      Validate(config);
      return config;
    }

    private: static std::filesystem::path DefaultPath () {
      if (const char* xdg = std::getenv("XDG_CONFIG_HOME"); xdg && *xdg) return std::filesystem::path(xdg) / Relative_Path;

      const char* home = std::getenv("HOME");
      if (!home) throw std::runtime_error("HOME is not set");
      return std::filesystem::path(home) / ".config" / Relative_Path;
    }

    private: static void Load () {
      loadedAt = std::filesystem::last_write_time(file);
      Current = Parse(Read());
      Logger::Info(ELogDomain::Config, "loaded {}", file.string());
    }

    private: static bool Reset () {
      if (loadedAt == std::filesystem::file_time_type {}) return false;

      loadedAt = {};
      Current = {};
      Logger::Info(ELogDomain::Config, "{} removed, using defaults", file.string());
      return true;
    }

    private: static std::string Read () {
      std::ifstream stream(file);
      return { std::istreambuf_iterator<char>(stream), {} };
    }

    private: static void Validate (const SConfig& config) {
      Require(config.clockFace >= 0 && config.clockFace < std::ssize(Consts::Protocol::CLOCK_FACES), "clockFace must be between 0 and 3");
      Require(config.background >= 0 && config.background < Consts::Protocol::BACKGROUNDS, "background must be between 0 and 2");
      Require(config.brightness >= 0 && config.brightness <= Consts::Protocol::MAX_BRIGHTNESS, "brightness must be between 0 and 100");
      Require(config.rotation >= 0 && config.rotation < Full_Turn && config.rotation % Rotation_Step == 0, "rotation must be 0, 90, 180 or 270");
      Require(!config.sensors.empty() && config.sensors.size() <= Consts::Protocol::MAX_SENSORS, "sensors must have 1 or 2 entries");
      Require(std::ranges::all_of(config.sensors, [](const SSensorSlot& sensor) { return sensor.label.size() <= Consts::Protocol::SENSOR_NAME_SIZE; }), "sensor labels must be at most 18 bytes");
      Require(IsColor(config.style.titleColor) && IsColor(config.style.valueColor), "colors must be #rrggbb");
      Require(IsFont(config.style.titleFont) && IsFont(config.style.valueFont), "fonts must be 0 or 1");
    }

    private: static bool IsColor (std::string_view color) {
      return color.size() == Color_Length && color.front() == '#'
        && std::ranges::all_of(color.substr(1), [](unsigned char digit) { return std::isxdigit(digit) != 0; });
    }

    private: static bool IsFont (int font) {
      return font >= 0 && font < Consts::Protocol::FONTS;
    }

    private: static void Require (bool valid, const char* message) {
      if (!valid) throw std::invalid_argument(message);
    }
  };
}
