using CCL.Types;
using DV.Localization;
using DV.Simulation.Cars;
using DV.Wheels;
using LocoSim.Definitions;
using LocoSim.Implementations;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

using UmmUI = UnityModManagerNet.UnityModManager.UI;

namespace CCL.Importer.Components
{
    internal class SimDataRecorderInternal : MonoBehaviour
    {
        private class PortData
        {
            public string Id;
            public Port Port;
            public int Mult;
            public Dictionary<int, (float Min, float Max)> Data;

            public PortData(string id, Port port)
            {
                Id = id;
                Port = port;
                Data = new();
                Mult = 4;
            }

            public void Record(int key)
            {
                float value = Port.Value * MultValues[Mult];
                float min;
                float max;

                if (Data.TryGetValue(key, out var data))
                {
                    min = Mathf.Min(data.Min, value);
                    max = Mathf.Max(data.Max, value);
                }
                else
                {
                    min = value;
                    max = value;
                }

                Data[key] = (min, max);
            }
        }

        private enum Status
        {
            Setting,
            Recording,
            Stopped
        }

        private const string ForceId = "GENERATED_FORCE";
        private const string PowerId = "GENERATED_POWER";
        private const string RefEnd = "(Ref)";

        private static readonly GUILayoutOption ButtonWidth = GUILayout.Width(80);
        private static readonly GUILayoutOption MultWidth = GUILayout.Width(50);
        private static readonly string[] MultOptions = new[]
        {
            "\u00B5",
            "m",
            "c",
            "d",
            "(None)",
            "da",
            "h",
            "k",
            "M",
            "G",
        };
        private static readonly float[] MultValues = new[]
        {
            1000000.0f,
            1000.0f,
            100.0f,
            10.0f,
            1.0f,
            0.1f,
            0.01f,
            0.001f,
            0.000001f,
            0.000000001f,
        };

        private static string[] NoKeys => new[] { "No Ports" };

        private Rect _windowRect = new(10f, 0f, 600, 300);
        private Vector2 _scroll = Vector2.zero;
        private TrainCar _car = null!;
        private SimulationFlow _flow = null!;
        private WheelslipController? _wheelslip;
        private DrivingForce _driving = null!;
        private List<PortData> _ports = new();
        private Port _xPort = null!;
        private Port _force = null!;
        private Port _power = null!;
        private Dictionary<string, Port>? _map;
        private string[] _keys = NoKeys;
        private int? _remove = null;
        private int? _portToAdd = null;
        private int _xPortIndex = 0;
        private int _lastPort = 0;
        private float _wheelslipThreshold = 0.05f;
        private Status _status = Status.Setting;

        private bool IsWheelslipping => _wheelslip != null && _wheelslip.wheelslip > _wheelslipThreshold;

        private void Start()
        {
            _car = TrainCar.Resolve(gameObject);

            if (_car == null)
            {
                Debug.LogError("Could not find TrainCar for SimDataRecorder");
                Destroy(this);
                return;
            }

            var controller = _car.SimController;

            if (controller == null)
            {
                Debug.LogError("TrainCar has no SimController for SimDataRecorder");
                Destroy(this);
                return;
            }

            _flow = controller.SimulationFlow;

            if (_flow == null)
            {
                Debug.LogError("SimController has no SimulationFlow for SimDataRecorder");
                Destroy(this);
                return;
            }

            _driving = controller.drivingForce;

            if (_driving == null)
            {
                Debug.LogError("SimController has no DrivingForce for SimDataRecorder");
                Destroy(this);
                return;
            }

            _wheelslip = controller.wheelslipController;
            _flow.TickEvent += OnTick;

            _force = new Port("car", new PortDefinition(
                PortType.READONLY_OUT,
                PortValueType.FORCE,
                "FORCE"));

            _power = new Port("car", new PortDefinition(
                PortType.READONLY_OUT,
                PortValueType.FORCE,
                "POWER"));

            _ports.Add(new PortData(ForceId, _force) { Mult = 7 });
            _ports.Add(new PortData(PowerId, _power) { Mult = 7 });

            RebuildMap();

            if (controller.tractionPortsFeeder != null)
            {
                _xPortIndex = Mathf.Max(0, Array.IndexOf(_keys, controller.tractionPortsFeeder.wheelSpeedKmhPortId));
            }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint && _portToAdd.HasValue)
            {
                TryAddPort(_keys[_portToAdd.Value]);
                _portToAdd = null;
            }

            _windowRect = GUILayout.Window(10001, _windowRect, Window, $"Sim Data Recorder - {_car.ID}");
        }

        private void Window(int id)
        {
            if (_remove.HasValue)
            {
                _ports.RemoveAt(_remove.Value);
                _remove = null;
            }

            // Port list section, can't change anything after recording has started.
            GUI.enabled = _status == Status.Setting;

            // X port selector.
            GUILayout.BeginHorizontal();
            GUILayout.Label("X Port", ButtonWidth);
            UmmUI.PopupToggleGroup(ref _xPortIndex, _keys, $"{_car.ID} Port List", 0);
            GUILayout.EndHorizontal();

            // Port list.
            _scroll = GUILayout.BeginScrollView(_scroll, GUI.skin.box);

            for (int i = 0; i < _ports.Count; i++)
            {
                var portId = _ports[i].Id;
                GUILayout.BeginHorizontal(GUI.skin.box);
                GUILayout.Label(portId);

                if (portId != ForceId && portId != PowerId)
                {
                    if (GUILayout.Button("Remove", ButtonWidth))
                    {
                        _remove = i;
                    }
                }

                UmmUI.PopupToggleGroup(ref _ports[i].Mult, MultOptions, "Metric Prefix", i, null, MultWidth);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();

            // Port selector.
            if (UmmUI.PopupToggleGroup(ref _lastPort, _keys, $"{_car.ID} Port List", 1) && _lastPort > 0)
            {
                _portToAdd = _lastPort;
                _lastPort = 0;
            }

            // Recording buttons.
            GUI.enabled = true;

            GUILayout.Label(_status == Status.Recording ? "Status: Recording..." : "Status: Stopped");

            if (_status == Status.Recording)
            {
                if (GUILayout.Button("Stop Recording"))
                {
                    _status = Status.Stopped;
                }
            }
            else
            {
                if (GUILayout.Button("Start Recording"))
                {
                    // Must successfully initialise before the first recording.
                    if (_status == Status.Setting && !Init())
                    {
                        Debug.LogError("Selected X port is not valid");
                        return;
                    }

                    _status = Status.Recording;
                }
            }

            GUI.enabled = _status == Status.Stopped;

            if (GUILayout.Button("Save Data"))
            {
                SaveData();
            }

            GUI.enabled = true;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Wheelslip Threshold");
            _wheelslipThreshold = Mathf.Clamp01(GUIHelper.FloatField(_wheelslipThreshold, 2));
            GUILayout.EndHorizontal();
        }

        private bool Init()
        {
            return _map != null && _map.TryGetValue(_keys[_xPortIndex], out _xPort) && _xPort != null;
        }

        private void OnTick()
        {
            if (_status != Status.Recording || IsWheelslipping) return;

            var key = Mathf.RoundToInt(_xPort.Value);

            _force.Value = _driving.generatedForce;
            _power.Value = _driving.generatedForce * _car.GetForwardSpeed();

            foreach (var item in _ports)
            {
                item.Record(key);
            }
        }

        private void SaveData()
        {
            var dict = new Dictionary<int, List<(float, float)>>();
            var sb = new StringBuilder(_xPort.id);

            foreach (var port in _ports)
            {
                sb.Append($",{port.Id} MIN,{port.Id} MAX");

                foreach (var item in port.Data)
                {
                    if (!dict.TryGetValue(item.Key, out var list))
                    {
                        list = new List<(float, float)>();
                    }

                    list.Add(item.Value);
                    dict[item.Key] = list;
                }
            }

            sb.AppendLine();

            foreach (var item in dict)
            {
                sb.Append(item.Key);

                foreach (var pair in item.Value)
                {
                    sb.Append(',');
                    sb.Append(pair.Item1);
                    sb.Append(',');
                    sb.Append(pair.Item2);
                }

                sb.AppendLine();
            }

            using var f = File.CreateText($"{LocalizationAPI.L(_car.carLivery.parentType.localizationKey)} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.csv");
            f.Write(sb.ToString());
        }

        private void RebuildMap()
        {
            if (_flow == null)
            {
                _keys = NoKeys;
                return;
            }

            _map ??= new();
            _map.Clear();

            foreach (var comp in _flow.OrderedSimComps)
            {
                foreach (var port in comp.GetAllPorts())
                {
                    _map[port.id] = port;
                }

                foreach (var portReference in comp.GetAllPortReferences())
                {
                    _map[AsReferenceId(portReference.id)] = portReference.GetPort();
                }
            }

            var temp = new List<string>() { "Select Port" };
            temp.AddRange(_map.Keys);
            _keys = temp.ToArray();
        }

        private static string AsReferenceId(string pordId)
        {
            return $"{pordId} {RefEnd}";
        }

        private void TryAddPort(string port)
        {
            if (_map == null)
            {
                Debug.LogWarning("DataRecorder does not have a port map to add ports");
                return;
            }

            if (_ports.Any(x => x.Id == port))
            {
                Debug.LogWarning("Port already added");
                return;
            }

            if (_map.TryGetValue(port, out var match))
            {
                if (match == null)
                {
                    RebuildMap();

                    if (port.EndsWith(RefEnd))
                    {
                        Debug.LogWarning($"Port reference '{port.Substring(0, port.Length - 6)}' is not connected");
                    }
                    else
                    {
                        Debug.LogError($"Port '{port}' is null, something has gone bad");
                    }
                }
                else
                {
                    _ports.Add(new PortData(port, match));
                }
            }
            else
            {
                RebuildMap();
                Debug.LogWarning($"Could not find port '{port}', map was rebuilt just in case");
            }
        }

        /// <summary>
        /// Gets or adds a <see cref="SimDataRecorderInternal"/> to a car with matching <paramref name="carId"/>.
        /// </summary>
        /// <param name="carId">The ID to match.</param>
        /// <returns>A <see cref="SimDataRecorderInternal"/> if successful, or <see langword="null"/> if not.</returns>
        public static SimDataRecorderInternal? GetOrAddToCarId(string carId)
        {
            if (!CarSpawner.Instance.TryGetTraincar(carId, out var car))
            {
                Debug.LogWarning($"Could not find car with ID {carId}");
                return null;
            }

            return GetOrAddToCar(car);
        }

        /// <summary>
        /// Gets or adds a <see cref="SimDataRecorderInternal"/> to the last locomotive used by the player.
        /// </summary>
        /// <returns>A <see cref="SimDataRecorderInternal"/> if successful, or <see langword="null"/> if not.</returns>
        public static SimDataRecorderInternal? GetOrAddToLastLoco()
        {
            var loco = PlayerManager.LastLoco;
            if (loco == null)
            {
                Debug.LogWarning($"Player has no last loco!");
                return null;
            }

            return GetOrAddToCar(loco);
        }

        private static SimDataRecorderInternal GetOrAddToCar(TrainCar car)
        {
            var comp = car.GetComponentInChildren<SimDataRecorderInternal>(true);

            if (comp != null)
            {
                comp.gameObject.SetActive(true);
                return comp;
            }

            comp = new GameObject("DATA").AddComponent<SimDataRecorderInternal>();
            comp.transform.parent = car.transform;
            comp.transform.ResetLocal();

            return comp;
        }
    }
}
