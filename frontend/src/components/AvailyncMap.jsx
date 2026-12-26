import { useEffect, useRef, useState } from "react";
import * as maplibregl from "maplibre-gl";
import maplibreWorkerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?url";
import "maplibre-gl/dist/maplibre-gl.css";

if (typeof maplibregl.setWorkerUrl === "function" && maplibreWorkerUrl) {
  maplibregl.setWorkerUrl(maplibreWorkerUrl);
}

const OPENFREEMAP_STYLE = "https://tiles.openfreemap.org/styles/liberty";
const OSM_FALLBACK_STYLE = {
  version: 8,
  sources: {
    osm: {
      type: "raster",
      tiles: ["https://tile.openstreetmap.org/{z}/{x}/{y}.png"],
      tileSize: 256,
      attribution: "© OpenStreetMap contributors",
    },
  },
  layers: [{ id: "osm", type: "raster", source: "osm" }],
};

export default function AvailyncMap({
  center = { lat: 31.5204, lng: 74.3587 },
  zoom = 12,
  destinationPin = null,
  onSelectDestination = null,
  markers = [],
  routeGeometry = null,
  livePosition = null,
  followUser = false,
  height = 360,
}) {
  const containerRef = useRef(null);
  const mapRef = useRef(null);
  const markersRef = useRef([]);
  const destMarkerRef = useRef(null);
  const liveMarkerRef = useRef(null);
  const fallbackRequestedRef = useRef(false);
  const mapErrorHandlerRef = useRef(null);
  const [mapError, setMapError] = useState(null);

  useEffect(() => {
    if (!containerRef.current) return undefined;

    let map;
    try {
      map = new maplibregl.Map({
        container: containerRef.current,
        style: OPENFREEMAP_STYLE,
        center: [center.lng, center.lat],
        zoom,
        attributionControl: true,
      });

      map.addControl(
        new maplibregl.NavigationControl({ showCompass: false }),
        "top-right",
      );

      mapErrorHandlerRef.current = () => {
        if (fallbackRequestedRef.current) return;
        fallbackRequestedRef.current = true;
        try {
          map.setStyle(OSM_FALLBACK_STYLE);
          setMapError(null);
        } catch {
          setMapError(
            "The map is temporarily unavailable. Provider results remain available.",
          );
        }
      };
      map.on("error", mapErrorHandlerRef.current);
      map.once("load", () => {
        map.resize();
      });

      mapRef.current = map;
    } catch {
      queueMicrotask(() =>
        setMapError("Interactive map requires WebGL support in your browser."),
      );
      return undefined;
    }

    let resizeObserver = null;
    if (typeof ResizeObserver !== "undefined" && containerRef.current) {
      resizeObserver = new ResizeObserver(() => {
        map.resize();
      });
      resizeObserver.observe(containerRef.current);
    }

    return () => {
      if (resizeObserver) {
        resizeObserver.disconnect();
      }
      if (mapErrorHandlerRef.current) {
        map.off("error", mapErrorHandlerRef.current);
        mapErrorHandlerRef.current = null;
      }
      markersRef.current.forEach((m) => m.remove());
      markersRef.current = [];
      if (destMarkerRef.current) destMarkerRef.current.remove();
      if (liveMarkerRef.current) liveMarkerRef.current.remove();
      map.remove();
      mapRef.current = null;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;
    map.flyTo({ center: [center.lng, center.lat], zoom, essential: true });
  }, [center.lat, center.lng, zoom]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map || !onSelectDestination) return undefined;

    const handleClick = (e) => {
      onSelectDestination({
        lat: Number(e.lngLat.lat.toFixed(6)),
        lng: Number(e.lngLat.lng.toFixed(6)),
      });
    };

    map.on("click", handleClick);
    return () => {
      map.off("click", handleClick);
    };
  }, [onSelectDestination]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;

    if (destMarkerRef.current) {
      destMarkerRef.current.remove();
      destMarkerRef.current = null;
    }

    if (destinationPin?.lat != null && destinationPin?.lng != null) {
      destMarkerRef.current = new maplibregl.Marker({ color: "#5BBB7B" })
        .setLngLat([destinationPin.lng, destinationPin.lat])
        .setPopup(
          new maplibregl.Popup({ offset: 18 }).setText(
            destinationPin.label || "Confirmed service destination",
          ),
        )
        .addTo(map);
    }
  }, [destinationPin]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;

    markersRef.current.forEach((m) => m.remove());
    markersRef.current = [];

    markers.forEach((item) => {
      if (item.lat == null || item.lng == null) return;
      const marker = new maplibregl.Marker({ color: "#1F4B3F" })
        .setLngLat([item.lng, item.lat])
        .setPopup(
          new maplibregl.Popup({ offset: 18 }).setText(
            item.title || "Provider",
          ),
        )
        .addTo(map);
      markersRef.current.push(marker);
    });
  }, [markers]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;

    const applyRoute = () => {
      if (map.getLayer("av-route-line")) map.removeLayer("av-route-line");
      if (map.getSource("av-route")) map.removeSource("av-route");

      if (!routeGeometry) return;

      map.addSource("av-route", {
        type: "geojson",
        data: {
          type: "Feature",
          properties: {},
          geometry: routeGeometry,
        },
      });
      map.addLayer({
        id: "av-route-line",
        type: "line",
        source: "av-route",
        layout: { "line-join": "round", "line-cap": "round" },
        paint: { "line-color": "#1F4B3F", "line-width": 4 },
      });
    };

    if (map.isStyleLoaded()) {
      applyRoute();
    } else {
      map.once("load", applyRoute);
    }
  }, [routeGeometry]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;

    if (livePosition?.lat != null && livePosition?.lng != null) {
      if (!liveMarkerRef.current) {
        const el = document.createElement("div");
        el.className = "av-live-gps-dot";
        el.title = "Your live GPS position";
        liveMarkerRef.current = new maplibregl.Marker({ element: el })
          .setLngLat([livePosition.lng, livePosition.lat])
          .addTo(map);
      } else {
        liveMarkerRef.current.setLngLat([livePosition.lng, livePosition.lat]);
      }

      if (followUser) {
        map.easeTo({
          center: [livePosition.lng, livePosition.lat],
          zoom: 16,
          pitch: 42,
          bearing: Number.isFinite(livePosition.heading)
            ? livePosition.heading
            : 0,
          duration: 700,
        });
      }
    } else if (liveMarkerRef.current) {
      liveMarkerRef.current.remove();
      liveMarkerRef.current = null;
    }
  }, [livePosition, followUser]);

  if (mapError) {
    return (
      <div
        className="av-card p-3 d-flex align-items-center justify-content-center text-muted small"
        style={{ height }}
      >
        {mapError}
      </div>
    );
  }

  return (
    <div
      className="position-relative rounded-4 overflow-hidden border"
      style={{ borderColor: "var(--av-border)" }}
    >
      <div ref={containerRef} style={{ width: "100%", height }} />
      <div
        className="px-2 py-1 small bg-white bg-opacity-75 position-absolute bottom-0 start-0"
        style={{ fontSize: "0.7rem", color: "var(--av-muted)" }}
      >
        Map tiles © OpenFreeMap / © OpenStreetMap contributors
      </div>
    </div>
  );
}
