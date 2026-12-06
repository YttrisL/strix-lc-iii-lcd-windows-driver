module;

#include <chrono>
#include <string_view>

export module StrixLcd.Consts.Display;

export namespace StrixLcd::Consts {
  class Display {
    public: static constexpr std::string_view SENSOR_UNIT = "°C";
    public: static constexpr std::string_view UNAVAILABLE_VALUE = "--";
    public: static constexpr std::chrono::seconds UPDATE_INTERVAL { 2 };
  };
}
