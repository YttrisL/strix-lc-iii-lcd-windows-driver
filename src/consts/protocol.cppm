module;

#include <array>
#include <cstddef>
#include <cstdint>
#include <string_view>

export module StrixLcd.Consts.Protocol;

export namespace StrixLcd::Consts {
  class Protocol {
    public: static constexpr std::string_view HID_ID = "HID_ID=0003:00000B05:00001B4F";
    public: static constexpr uint8_t REPORT_ID = 0xEC;
    public: static constexpr uint8_t READ_FLAG = 0x80;
    public: static constexpr uint8_t WRITE_FLAG = 0x01;
    public: static constexpr uint8_t CMD_CLOCK = 0x11;
    public: static constexpr uint8_t CMD_FINISH = 0x51;
    public: static constexpr uint8_t CMD_SETTINGS = 0x5C;
    public: static constexpr uint8_t CMD_DISPLAY = 0x5D;
    public: static constexpr uint8_t CMD_STYLE = 0x5E;
    public: static constexpr uint8_t CMD_SENSOR_TEXT = 0x5F;
    public: static constexpr uint8_t CMD_STATUS = 0x99;
    public: static constexpr uint8_t CLOCK_TAG = 0xC6;
    public: static constexpr uint8_t DISPLAY_TAG = 0x01;
    public: static constexpr size_t SENSOR_NAME_OFFSET = 4;
    public: static constexpr size_t SENSOR_NAME_SIZE = 18;
    public: static constexpr size_t MAX_SENSORS = 2;
    public: static constexpr size_t STYLE_BLOCKS = 3;
    public: static constexpr int BACKGROUNDS = 3;
    public: static constexpr int FONTS = 2;
    public: static constexpr int MAX_BRIGHTNESS = 100;
    public: static constexpr uint8_t MODE_MONITOR = 0x21;
    public: static constexpr uint8_t MODE_ANIMATION = 0x14;
    public: static constexpr std::array<std::array<uint8_t, 3>, 4> CLOCK_FACES {{
      { 0x22, 0x00, 0x00 },
      { 0x22, 0x01, 0x00 },
      { 0x08, 0x00, 0x01 },
      { 0x08, 0x01, 0x01 }
    }};
    public: static constexpr uint8_t STATIC_DURATION = 0x05;
    public: static constexpr uint8_t ANIMATION_DURATION = 0x01;
    public: static constexpr uint8_t FINISH_STATIC = 0x1F;
    public: static constexpr uint8_t FINISH_ANIMATION = 0x14;
  };
}
