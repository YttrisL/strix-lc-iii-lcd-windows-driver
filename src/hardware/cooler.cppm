module;

#include <fcntl.h>
#include <poll.h>
#include <unistd.h>

#include <cerrno>
#include <ctime>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <optional>
#include <string>
#include <string_view>
#include <system_error>

#include "config.hh"
#include "hardware/cooler.hh"

export module StrixLcd.Hardware.Cooler;

import StrixLcd.Consts.Protocol;
import StrixLcd.Utils.Packets;

export namespace StrixLcd::Hardware {
  class Cooler {
    private: static constexpr std::string_view Hidraw_Root = "/sys/class/hidraw";
    private: static constexpr int Read_Timeout_Ms = 1000;

    private: static inline int fd = -1;

    public: static void Apply (const SConfig& config) {
      Guard([&] {
        const TReport settings = Transfer(Utils::Packets::SettingsRequest());
        if (settings[1] != Consts::Protocol::CMD_SETTINGS) throw std::system_error(std::make_error_code(std::errc::protocol_error), "settings read");

        Transfer(Utils::Packets::Settings(settings, config));
        Transfer(Utils::Packets::Clock(LocalTime()));
        Transfer(Utils::Packets::Style(config));
        Transfer(Utils::Packets::Display(config));
        Transfer(Utils::Packets::Finish(config.mode));
      });
    }

    public: static void ShowSensor (const SSensorText& text) {
      Guard([&] {
        Transfer(Utils::Packets::StatusRequest());
        Transfer(Utils::Packets::SensorText(text));
      });
    }

    public: static void Ping () {
      Guard([] { Transfer(Utils::Packets::StatusRequest()); });
    }

    public: static std::optional<std::filesystem::path> FindDevice () {
      for (const auto& entry : std::filesystem::directory_iterator(Hidraw_Root)) {
        std::ifstream uevent(entry.path() / "device" / "uevent");
        const std::string content(std::istreambuf_iterator<char>(uevent), {});
        if (content.contains(Consts::Protocol::HID_ID)) return std::filesystem::path("/dev") / entry.path().filename();
      }

      return std::nullopt;
    }

    public: static void Close () {
      if (fd < 0) return;
      ::close(fd);
      fd = -1;
    }

    private: template <typename F> static void Guard (F&& transfers) {
      try {
        transfers();
      } catch (const std::system_error&) {
        Close();
        throw;
      }
    }

    private: static TReport Transfer (const TReport& report) {
      Open();
      if (::write(fd, report.data(), report.size()) < 0) throw std::system_error(errno, std::generic_category(), "hidraw write");

      TReport response {};
      pollfd pending { .fd = fd, .events = POLLIN, .revents = 0 };
      if (::poll(&pending, 1, Read_Timeout_Ms) <= 0) return response;

      if (::read(fd, response.data(), response.size()) < 0) throw std::system_error(errno, std::generic_category(), "hidraw read");
      return response;
    }

    private: static void Open () {
      if (fd >= 0) return;

      const auto device = FindDevice();
      if (!device) throw std::system_error(std::make_error_code(std::errc::no_such_device), "cooler not found");

      fd = ::open(device->c_str(), O_RDWR | O_CLOEXEC);
      if (fd < 0) throw std::system_error(errno, std::generic_category(), "open " + device->string());
    }

    private: static std::tm LocalTime () {
      const std::time_t now = std::time(nullptr);
      std::tm local {};
      ::localtime_r(&now, &local);
      return local;
    }
  };
}
