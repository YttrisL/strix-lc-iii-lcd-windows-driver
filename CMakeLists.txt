cmake_minimum_required(VERSION 3.28)
project(StrixLcd VERSION 0.1.0 LANGUAGES CXX)

# ==========================================================
# Standard / basic settings
# ==========================================================
set(CMAKE_CXX_STANDARD 26)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

include(GNUInstallDirs)
include(FetchContent)

# ==========================================================
# nlohmann_json (system package when available)
# ==========================================================
FetchContent_Declare(
  nlohmann_json
  URL https://github.com/nlohmann/json/releases/download/v3.12.0/json.tar.xz
  SYSTEM
  FIND_PACKAGE_ARGS 3.11
)
FetchContent_MakeAvailable(nlohmann_json)

# ==========================================================
# Warning / sanitizer flags (own targets only)
# ==========================================================
add_library(StrixLcd_Flags INTERFACE)
target_compile_options(StrixLcd_Flags INTERFACE
  -Wall -Wextra -Wpedantic -Wshadow
  $<$<CONFIG:Debug>:-fsanitize=address,undefined -fno-omit-frame-pointer>
)
target_link_options(StrixLcd_Flags INTERFACE
  $<$<CONFIG:Debug>:-fsanitize=address,undefined>
)

# ==========================================================
# Core library (modules shared by daemon, tests and app)
# ==========================================================
file(GLOB_RECURSE STRIX_MODULES CONFIGURE_DEPENDS src/*.cppm)
add_library(StrixLcd_Lib STATIC)
target_sources(StrixLcd_Lib PUBLIC
  FILE_SET CXX_MODULES FILES ${STRIX_MODULES}
)
target_include_directories(StrixLcd_Lib PUBLIC include)
target_link_libraries(StrixLcd_Lib PUBLIC StrixLcd_Flags nlohmann_json::nlohmann_json ${CMAKE_DL_LIBS})

# ==========================================================
# Daemon executable
# ==========================================================
add_executable(strix-lcd-daemon src/main.cpp)
target_link_libraries(strix-lcd-daemon PRIVATE StrixLcd_Lib)

# ==========================================================
# Unit tests (GoogleTest)
# ==========================================================
option(STRIX_BUILD_TESTS "Build unit tests" ON)
if(STRIX_BUILD_TESTS)
  enable_testing()
  find_package(GTest REQUIRED)
  include(GoogleTest)
  file(GLOB_RECURSE TEST_SOURCES CONFIGURE_DEPENDS testing/*.cpp)
  add_executable(StrixLcd_Tests ${TEST_SOURCES})
  target_link_libraries(StrixLcd_Tests PRIVATE StrixLcd_Lib GTest::gtest_main)
  gtest_discover_tests(StrixLcd_Tests)
endif()

# ==========================================================
# Install
# ==========================================================
configure_file(systemd/strix-lcd.service.in strix-lcd.service @ONLY)
install(TARGETS strix-lcd-daemon RUNTIME DESTINATION ${CMAKE_INSTALL_BINDIR})
install(FILES ${CMAKE_CURRENT_BINARY_DIR}/strix-lcd.service DESTINATION lib/systemd/user)
