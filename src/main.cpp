import StrixLcd.Config;
import StrixLcd.Core.Daemon;

int main () {
  StrixLcd::Config::Initialize();
  StrixLcd::Core::Daemon::Run();
  return 0;
}
