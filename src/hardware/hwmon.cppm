module;

#include <filesystem>
#include <format>
#include <fstream>
#include <stdexcept>
#include <string>
#include <string_view>

export module StrixLcd.Hardware.Hwmon;

export namespace StrixLcd::Hardware {
  class Hwmon {
    private: static constexpr std::string_view Root_Path = "/sys/class/hwmon";
    private: static constexpr std::string_view Cpu_Driver = "k10temp";
    private: static constexpr std::string_view Cpu_Input = "temp1_input";

    public: static std::filesystem::path FindCpuSensor (const std::filesystem::path& root = Root_Path) {
      for (const auto& entry : std::filesystem::directory_iterator(root)) {
        if (ReadLine(entry.path() / "name") == Cpu_Driver) return entry.path() / Cpu_Input;
      }

      throw std::runtime_error(std::format("{} sensor not found in {}", Cpu_Driver, root.string()));
    }

    public: static double ReadCelsius (const std::filesystem::path& sensor) {
      return std::stod(ReadLine(sensor)) / 1000.0;
    }

    private: static std::string ReadLine (const std::filesystem::path& path) {
      std::ifstream file(path);
      std::string line;
      std::getline(file, line);
      return line;
    }
  };
}
