using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class WeatherService
    {
        static WeatherService()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private static Task<string> DownloadStringAsync(string url)
        {
            return Task.Run(delegate
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.UserAgent = "PulseDesk/1.0";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            });
        }

        public async Task<WeatherInfo> FetchWeatherAsync(string city, double lat, double lon)
        {
            var info = new WeatherInfo { City = city };
            try
            {
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
                    lat, lon);

                string json = await DownloadStringAsync(url);
                var data = Deserialize<OpenMeteoForecastResponse>(json);
                if (data == null || data.current == null)
                {
                    info.HasError = true;
                    return info;
                }

                info.IsLoaded = true;
                info.TemperatureC = data.current.temperature_2m;
                info.ApparentTempC = data.current.apparent_temperature;
                info.HumidityPercent = (int)Math.Round(data.current.relative_humidity_2m);
                info.WindKmh = data.current.wind_speed_10m;
                info.WeatherCode = data.current.weather_code;
                info.IsDay = data.current.is_day == 1;
                info.UpdatedAt = DateTime.Now;

                if (data.daily != null &&
                    data.daily.temperature_2m_min != null && data.daily.temperature_2m_min.Length > 0 &&
                    data.daily.temperature_2m_max != null && data.daily.temperature_2m_max.Length > 0)
                {
                    info.MinTempC = data.daily.temperature_2m_min[0];
                    info.MaxTempC = data.daily.temperature_2m_max[0];
                }
                else
                {
                    info.MinTempC = info.TemperatureC;
                    info.MaxTempC = info.TemperatureC;
                }

                string desc;
                string glyph;
                MapWmoCode(info.WeatherCode, info.IsDay, out desc, out glyph);
                info.Description = desc;
                info.IconGlyph = glyph;
                return info;
            }
            catch
            {
                info.HasError = true;
                return info;
            }
        }

        public async Task<List<WeatherLocationResult>> SearchCitiesAsync(string query)
        {
            var results = new List<WeatherLocationResult>();
            if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
                return results;

            try
            {
                string encoded = Uri.EscapeDataString(query.Trim());
                string lang = Uri.EscapeDataString(Loc.Current);
                string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + encoded + "&count=6&language=" + lang + "&format=json";
                string json = await DownloadStringAsync(url);
                var data = Deserialize<OpenMeteoGeoResponse>(json);
                if (data != null && data.results != null)
                {
                    foreach (var r in data.results)
                    {
                        results.Add(new WeatherLocationResult
                        {
                            Name = r.name ?? "",
                            Admin1 = r.admin1 ?? "",
                            Country = r.country ?? "",
                            Latitude = r.latitude,
                            Longitude = r.longitude
                        });
                    }
                }
            }
            catch { }
            return results;
        }

        private static T Deserialize<T>(string json) where T : class
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (var ms = new MemoryStream(bytes))
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                return ser.ReadObject(ms) as T;
            }
        }

        public static string GetWmoDescription(int code, bool isDay)
        {
            string desc;
            string glyph;
            MapWmoCode(code, isDay, out desc, out glyph);
            return desc;
        }

        private static void MapWmoCode(int code, bool isDay, out string desc, out string glyph)
        {
            switch (code)
            {
                case 0:
                    desc = Loc.Get(isDay ? "wmo_sun" : "wmo_clear_night");
                    glyph = isDay ? "sun" : "moon";
                    return;
                case 1:
                    desc = Loc.Get(isDay ? "wmo_partly_day" : "wmo_partly_night");
                    glyph = isDay ? "partly" : "moon";
                    return;
                case 2:
                    desc = Loc.Get("wmo_partly_cloudy");
                    glyph = "partly";
                    return;
                case 3:
                    desc = Loc.Get("wmo_overcast");
                    glyph = "cloud";
                    return;
                case 45:
                case 48:
                    desc = Loc.Get("wmo_fog");
                    glyph = "cloud";
                    return;
                case 51:
                case 53:
                case 55:
                case 56:
                case 57:
                    desc = Loc.Get("wmo_drizzle");
                    glyph = "rain";
                    return;
                case 61:
                case 63:
                case 65:
                case 66:
                case 67:
                case 80:
                case 81:
                case 82:
                    desc = Loc.Get("wmo_rain");
                    glyph = "rain";
                    return;
                case 71:
                case 73:
                case 75:
                case 77:
                case 85:
                case 86:
                    desc = Loc.Get("wmo_snow");
                    glyph = "snow";
                    return;
                case 95:
                case 96:
                case 99:
                    desc = Loc.Get("wmo_storm");
                    glyph = "storm";
                    return;
                default:
                    desc = Loc.Get("wmo_variable");
                    glyph = "cloud";
                    return;
            }
        }

        [DataContract]
        private class OpenMeteoForecastResponse
        {
            [DataMember] public CurrentWeatherDto current { get; set; }
            [DataMember] public DailyWeatherDto daily { get; set; }
        }

        [DataContract]
        private class CurrentWeatherDto
        {
            [DataMember] public double temperature_2m { get; set; }
            [DataMember] public double relative_humidity_2m { get; set; }
            [DataMember] public double apparent_temperature { get; set; }
            [DataMember] public int is_day { get; set; }
            [DataMember] public int weather_code { get; set; }
            [DataMember] public double wind_speed_10m { get; set; }
        }

        [DataContract]
        private class DailyWeatherDto
        {
            [DataMember] public double[] temperature_2m_max { get; set; }
            [DataMember] public double[] temperature_2m_min { get; set; }
        }

        [DataContract]
        private class OpenMeteoGeoResponse
        {
            [DataMember] public GeoResultDto[] results { get; set; }
        }

        [DataContract]
        private class GeoResultDto
        {
            [DataMember] public string name { get; set; }
            [DataMember] public string admin1 { get; set; }
            [DataMember] public string country { get; set; }
            [DataMember] public double latitude { get; set; }
            [DataMember] public double longitude { get; set; }
        }
    }
}
