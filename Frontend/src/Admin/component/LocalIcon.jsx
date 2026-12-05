import PersonOutline from "@mui/icons-material/PersonOutline";
import SettingsOutlined from "@mui/icons-material/SettingsOutlined";
import CalendarMonthOutlined from "@mui/icons-material/CalendarMonthOutlined";
import LogoutRounded from "@mui/icons-material/LogoutRounded";
import SearchRounded from "@mui/icons-material/SearchRounded";
import NotificationsNoneOutlined from "@mui/icons-material/NotificationsNoneOutlined";
import MoreHorizRounded from "@mui/icons-material/MoreHorizRounded";
import DashboardOutlined from "@mui/icons-material/DashboardOutlined";
import MapOutlined from "@mui/icons-material/MapOutlined";
import MenuRounded from "@mui/icons-material/MenuRounded";
import CloseRounded from "@mui/icons-material/CloseRounded";
import OutlinedFlag from "@mui/icons-material/OutlinedFlag";

// Bundled MUI icons: no request to an external icon CDN.
export function Icon({ icon = "", width = 24, height, ...props }) {
  const Component = /user|person|group|table/.test(icon) ? PersonOutline : /setting/.test(icon) ? SettingsOutlined :
    /calendar/.test(icon) ? CalendarMonthOutlined : /logout/.test(icon) ? LogoutRounded : /search/.test(icon) ? SearchRounded :
    /notification|bell/.test(icon) ? NotificationsNoneOutlined : /map/.test(icon) ? MapOutlined : /menu/.test(icon) ? MenuRounded :
    /close|times/.test(icon) ? CloseRounded : /dashboard/.test(icon) ? DashboardOutlined : /flag/.test(icon) ? OutlinedFlag : MoreHorizRounded;
  return <Component {...props} aria-hidden="true" style={{ width, height: height || width, ...props.style }} />;
}
