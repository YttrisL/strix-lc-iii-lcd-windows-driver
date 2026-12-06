#include <gtest/gtest.h>

#include <chrono>
#include <filesystem>
#include <fstream>
#include <stdexcept>
#include <string>

#include "config.hh"

import StrixLcd.Config;

using StrixLcd::Config;
using StrixLcd::EMode;
using StrixLcd::ESource;

namespace {
  class ConfigFile : public testing::Test {
    protected: std::filesystem::path root = std::filesystem::path(testing::TempDir()) / "strix-lcd-config";
    protected: std::filesystem::path file = root / "config.json";

    protected: void SetUp () override {
      std::filesystem::remove_all(root);
      std::filesystem::create_directories(root);
    }

    protected: void TearDown () override {
      std::filesystem::remove_all(root);
    }

    protected: void Save (const std::string& json, std::chrono::seconds age) {
      std::ofstream(file) << json;
      std::filesystem::last_write_time(file, std::filesystem::file_time_type::clock::now() - age);
    }
  };
}

TEST(Config, ParsesEveryField) {
  const auto config = Config::Parse(R"({
    "mode": "clock", "clockFace": 2, "background": 1, "brightness": 80, "rotation": 270,
    "sensors": [{ "label": "CPU", "source": "cpu" }, { "label": "GPU", "source": "gpu" }],
    "style": { "titleColor": "#ff0000", "titleFont": 0, "valueColor": "#00FF00", "valueFont": 1 }
  })");

  EXPECT_EQ(config.mode, EMode::Clock);
  EXPECT_EQ(config.clockFace, 2);
  EXPECT_EQ(config.background, 1);
  EXPECT_EQ(config.brightness, 80);
  EXPECT_EQ(config.rotation, 270);
  ASSERT_EQ(config.sensors.size(), 2U);
  EXPECT_EQ(config.sensors[1].label, "GPU");
  EXPECT_EQ(config.sensors[1].source, ESource::Gpu);
  EXPECT_EQ(config.style.titleColor, "#ff0000");
  EXPECT_EQ(config.style.valueFont, 1);
}

TEST(Config, EmptyObjectUsesDefaults) {
  const auto config = Config::Parse("{}");
  EXPECT_EQ(config.mode, EMode::Monitor);
  EXPECT_EQ(config.background, 2);
  ASSERT_EQ(config.sensors.size(), 1U);
  EXPECT_EQ(config.sensors[0].source, ESource::Cpu);
}

TEST(Config, RejectsMalformedJson) {
  EXPECT_THROW(Config::Parse("{ \"mode\": "), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "brightness": "high" })"), std::invalid_argument);
}

TEST(Config, RejectsOutOfRangeValues) {
  EXPECT_THROW(Config::Parse(R"({ "brightness": 101 })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "rotation": 45 })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "clockFace": 4 })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "background": 3 })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "sensors": [] })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "sensors": [{}, {}, {}] })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "sensors": [{ "label": "A label that is too long" }] })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "style": { "titleColor": "red" } })"), std::invalid_argument);
  EXPECT_THROW(Config::Parse(R"({ "style": { "valueFont": 2 } })"), std::invalid_argument);
}

TEST_F(ConfigFile, MissingFileUsesDefaults) {
  Config::Initialize(file);
  EXPECT_EQ(Config::Current.mode, EMode::Monitor);
  EXPECT_FALSE(Config::Refresh());
}

TEST_F(ConfigFile, LoadsFileOnInitialize) {
  Save(R"({ "brightness": 80 })", std::chrono::seconds(20));
  Config::Initialize(file);
  EXPECT_EQ(Config::Current.brightness, 80);
  EXPECT_FALSE(Config::Refresh());
}

TEST_F(ConfigFile, InvalidFileOnInitializeExits) {
  Save(R"({ "brightness": 500 })", std::chrono::seconds(20));
  EXPECT_EXIT(Config::Initialize(file), testing::ExitedWithCode(1), "brightness must be between 0 and 100");
}

TEST_F(ConfigFile, RefreshesOnlyWhenFileChanges) {
  Config::Initialize(file);
  Save(R"({ "brightness": 80 })", std::chrono::seconds(20));
  EXPECT_TRUE(Config::Refresh());
  EXPECT_EQ(Config::Current.brightness, 80);
  EXPECT_FALSE(Config::Refresh());

  Save(R"({ "brightness": 10 })", std::chrono::seconds(10));
  EXPECT_TRUE(Config::Refresh());
  EXPECT_EQ(Config::Current.brightness, 10);
}

TEST_F(ConfigFile, InvalidFileOnRefreshKeepsPreviousConfig) {
  Save(R"({ "brightness": 80 })", std::chrono::seconds(20));
  Config::Initialize(file);

  Save(R"({ "brightness": 500 })", std::chrono::seconds(10));
  EXPECT_FALSE(Config::Refresh());
  EXPECT_EQ(Config::Current.brightness, 80);
  EXPECT_FALSE(Config::Refresh());
}

TEST_F(ConfigFile, DeletedFileRestoresDefaults) {
  Save(R"({ "brightness": 80 })", std::chrono::seconds(20));
  Config::Initialize(file);

  std::filesystem::remove(file);
  EXPECT_TRUE(Config::Refresh());
  EXPECT_EQ(Config::Current.brightness, 30);
}
