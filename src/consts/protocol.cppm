module;

#include <cstddef>
#include <cstdint>
#include <string_view>

export module StrixLcd.Consts.Protocol;

export namespace StrixLcd::Consts {
  class Protocol {
    public: static constexpr std::string_view HID_ID = "HID_ID=0003:00000B05:00001B4F";
    public: static constexpr uint8_t REPORT_ID = 0xEC;
    public: static constexpr uint8_t CMD_STATUS = 0x99;
    public: static constexpr uint8_t CMD_SENSOR_TEXT = 0x5F;
    public: static constexpr size_t SENSOR_NAME_OFFSET = 4;
    public: static constexpr size_t SENSOR_NAME_SIZE = 18;
  };
}
