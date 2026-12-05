import { GoogleMap, LoadScript } from "@react-google-maps/api";
import { ExternalMediaNotice } from "../../components/privacy/PrivacyControls";
export default function MapExample() {
  const key = import.meta.env.VITE_GOOGLE_MAPS_API_KEY;
  if (!key) return <p>Google Maps is not configured. Configure a domain-restricted browser API key to enable the map.</p>;
  return <ExternalMediaNotice label="Google Maps"><div className="admin-card admin-map-card"><LoadScript googleMapsApiKey={key}><GoogleMap mapContainerClassName="admin-map" zoom={4} center={{lat: 22.5, lng: 79}} /></LoadScript></div></ExternalMediaNotice>;
}