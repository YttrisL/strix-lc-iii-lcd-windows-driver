module;

#include <dlfcn.h>

#include <format>
#include <stdexcept>
#include <string_view>

#include "hardware/nvidia.hh"

export module StrixLcd.Hardware.Nvidia;

export namespace StrixLcd::Hardware {
  class Nvidia {
    private: static constexpr std::string_view Library = "libnvidia-ml.so.1";
    private: static constexpr int Success = 0;
    private: static constexpr int Gpu_Sensor = 0;
    private: static constexpr unsigned int First_Gpu = 0;

    private: static inline TNvmlDevice device = nullptr;
    private: static inline TNvmlTemperature temperature = nullptr;

    public: static double ReadCelsius () {
      Open();
      unsigned int celsius = 0;
      Check(temperature(device, Gpu_Sensor, &celsius), "nvmlDeviceGetTemperature");
      return celsius;
    }

    private: static void Open () {
      if (device) return;

      void* library = ::dlopen(Library.data(), RTLD_LAZY | RTLD_LOCAL);
      if (!library) throw std::runtime_error(std::format("{} not available", Library));

      Check(Resolve<TNvmlInit>(library, "nvmlInit_v2")(), "nvmlInit_v2");
      temperature = Resolve<TNvmlTemperature>(library, "nvmlDeviceGetTemperature");
      Check(Resolve<TNvmlDeviceByIndex>(library, "nvmlDeviceGetHandleByIndex_v2")(First_Gpu, &device), "nvmlDeviceGetHandleByIndex_v2");
    }

    private: template <typename T> static T Resolve (void* library, const char* symbol) {
      void* address = ::dlsym(library, symbol);
      if (!address) throw std::runtime_error(std::format("{} missing in {}", symbol, Library));
      return reinterpret_cast<T>(address);
    }

    private: static void Check (int status, std::string_view call) {
      if (status != Success) throw std::runtime_error(std::format("{} failed with NVML error {}", call, status));
    }
  };
}
