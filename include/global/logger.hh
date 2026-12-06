#pragma once

#include <cstdint>
#include <format>
#include <iostream>
#include <string>
#include <string_view>
#include <utility>

namespace StrixLcd {
  enum class ELogLevel  : uint8_t { Info, Warn, Error };
  enum class ELogDomain : uint8_t { System, Hardware, Config };

  class Logger {
    public: template <typename ... Args>
    static void Info (ELogDomain domain, std::format_string<Args ...> message, Args&& ... args) {
      Write(ELogLevel::Info, domain, std::format(message, std::forward<Args>(args) ...));
    }

    public: template <typename ... Args>
    static void Warn (ELogDomain domain, std::format_string<Args ...> message, Args&& ... args) {
      Write(ELogLevel::Warn, domain, std::format(message, std::forward<Args>(args) ...));
    }

    public: template <typename ... Args>
    static void Error (ELogDomain domain, std::format_string<Args ...> message, Args&& ... args) {
      Write(ELogLevel::Error, domain, std::format(message, std::forward<Args>(args) ...));
    }

    private: static void Write (ELogLevel level, ELogDomain domain, const std::string& message) {
      std::clog << std::format("[{}] [{}] {}", Name(level), Name(domain), message) << std::endl;
    }

    private: static std::string_view Name (ELogLevel level) {
      switch (level) {
        case ELogLevel::Info:  return "INFO";
        case ELogLevel::Warn:  return "WARN";
        case ELogLevel::Error: return "ERROR";
      }

      return "?????";
    }

    private: static std::string_view Name (ELogDomain domain) {
      switch (domain) {
        case ELogDomain::System:   return "system";
        case ELogDomain::Hardware: return "hardware";
        case ELogDomain::Config:   return "config";
      }

      return "unknown";
    }
  };
}
