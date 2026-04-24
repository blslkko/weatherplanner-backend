import json
import math
import sys

import numpy as np
import xarray as xr


def load_request():
    raw = sys.stdin.read()
    if not raw.strip():
        raise ValueError("empty extraction request")
    return json.loads(raw)


def open_short_name(file_path, short_name, cache):
    if short_name in cache:
        return cache[short_name]

    dataset = xr.open_dataset(
        file_path,
        engine="cfgrib",
        backend_kwargs={
            "filter_by_keys": {"shortName": short_name},
            "indexpath": "",
        },
    )

    data_vars = list(dataset.data_vars)
    if not data_vars:
        raise ValueError(f"no data variable found for shortName={short_name}")

    cache[short_name] = {
        "dataset": dataset,
        "var_name": data_vars[0],
        "values": dataset[data_vars[0]].values,
        "latitudes": dataset["latitude"].values,
        "longitudes": dataset["longitude"].values,
    }
    return cache[short_name]


def resolve_indices(latitudes, longitudes, bbox, max_cells):
    lat_mask = (latitudes >= bbox["minLatitude"]) & (latitudes <= bbox["maxLatitude"])
    lon_mask = (longitudes >= bbox["minLongitude"]) & (longitudes <= bbox["maxLongitude"])

    lat_indices = np.where(lat_mask)[0]
    lon_indices = np.where(lon_mask)[0]
    if lat_indices.size == 0 or lon_indices.size == 0:
        return np.array([], dtype=int), np.array([], dtype=int)

    total = int(lat_indices.size * lon_indices.size)
    if total <= max_cells:
        return lat_indices, lon_indices

    stride = int(math.ceil(math.sqrt(total / max_cells)))
    return lat_indices[::stride], lon_indices[::stride]


def compute_values(variable_request, cache, file_path):
    derivation = variable_request["derivationKind"]
    element = variable_request["element"]
    source_variables = variable_request.get("sourceVariables", [])

    if derivation == "direct":
        last_error = None
        for short_name in source_variables:
            try:
                payload = open_short_name(file_path, short_name, cache)
                values = payload["values"].astype(np.float64)
                return payload, convert_direct_values(element, short_name, values)
            except Exception as exc:  # noqa: BLE001
                last_error = exc
        raise last_error or ValueError(f"no direct source variable available for {element}")

    if derivation == "relative_humidity_2m":
        temperature = open_short_name(file_path, source_variables[0], cache)
        dew_point = open_short_name(file_path, source_variables[1], cache)
        temp_c = temperature["values"].astype(np.float64) - 273.15
        dew_c = dew_point["values"].astype(np.float64) - 273.15
        rh = 100.0 * np.exp(
            (17.625 * dew_c) / (243.04 + dew_c)
            - (17.625 * temp_c) / (243.04 + temp_c)
        )
        return temperature, np.clip(rh, 0.0, 100.0)

    if derivation == "wind_vector_10m":
        u_payload = open_short_name(file_path, source_variables[0], cache)
        v_payload = open_short_name(file_path, source_variables[1], cache)
        u_values = u_payload["values"].astype(np.float64)
        v_values = v_payload["values"].astype(np.float64)
        if element == "wind_speed":
            return u_payload, np.sqrt(np.square(u_values) + np.square(v_values))

        direction = (np.degrees(np.arctan2(-u_values, -v_values)) + 360.0) % 360.0
        return u_payload, direction

    raise ValueError(f"unsupported derivation kind: {derivation}")


def convert_direct_values(element, short_name, values):
    if element == "temperature":
        return values - 273.15
    if element == "pressure" and np.nanmax(values) > 2000:
        return values / 100.0
    if element == "precipitation" and short_name == "tp":
        return values * 1000.0
    if element in {"humidity", "cloud_cover"} and np.nanmax(values) <= 1.0001:
        return values * 100.0
    return values


def unit_for_element(element):
    return {
        "temperature": "C",
        "humidity": "%",
        "wind_speed": "m/s",
        "wind_direction": "deg",
        "pressure": "hPa",
        "precipitation": "mm",
        "cloud_cover": "%",
    }.get(element)


def build_cells(latitudes, longitudes, values, lat_indices, lon_indices):
    cells = []
    for lat_idx in lat_indices:
        for lon_idx in lon_indices:
            raw_value = float(values[lat_idx, lon_idx])
            cells.append(
                {
                    "latitude": float(latitudes[lat_idx]),
                    "longitude": float(longitudes[lon_idx]),
                    "value": None if math.isnan(raw_value) else raw_value,
                }
            )
    return cells


def main():
    request = load_request()
    file_path = request["filePath"]
    bbox = request["boundingBox"]
    max_cells = max(int(request.get("maxCellsPerSlice", 4096)), 256)
    cache = {}
    slices = []

    for variable in request.get("variables", []):
        payload, values = compute_values(variable, cache, file_path)
        latitudes = payload["latitudes"]
        longitudes = payload["longitudes"]
        lat_indices, lon_indices = resolve_indices(latitudes, longitudes, bbox, max_cells)
        if lat_indices.size == 0 or lon_indices.size == 0:
            continue

        slices.append(
            {
                "validTime": request["validTimeUtc"],
                "element": variable["element"],
                "unit": unit_for_element(variable["element"]),
                "latitudeResolution": abs(float(latitudes[1] - latitudes[0])) if latitudes.size > 1 else None,
                "longitudeResolution": abs(float(longitudes[1] - longitudes[0])) if longitudes.size > 1 else None,
                "cells": build_cells(latitudes, longitudes, values, lat_indices, lon_indices),
            }
        )

    print(json.dumps({"success": True, "slices": slices}, ensure_ascii=False))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        print(json.dumps({"success": False, "errorMessage": str(exc)}, ensure_ascii=False))
        sys.exit(1)
