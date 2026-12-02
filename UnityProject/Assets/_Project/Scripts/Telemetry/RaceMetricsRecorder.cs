using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using GameAI.AI;
using GameAI.Vehicles;

namespace GameAI.Race
{
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class RaceMetricsRecorder : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private RaceProgressTracker progressTracker;
        [SerializeField] private RaceGapCalculator gapCalculator;
        [SerializeField] private RubberBandController rubberBandController;
        [SerializeField] private VehicleController playerVehicle;
        [SerializeField] private VehicleController aiVehicle;
        [SerializeField] private WaypointFollower aiFollower;

        [Header("Recording")]
        [SerializeField, Min(0.02f)]
        private float sampleInterval = 0.1f;

        [SerializeField, Min(0.1f)]
        private float flushInterval = 1f;

        [SerializeField]
        private bool startRecordingOnPlay = true;

        private StreamWriter writer;

        private bool isRecording;
        private int sampleIndex;

        private float recordingStartTime;
        private float nextSampleTime;
        private float nextFlushTime;

        private string outputFilePath;

        public bool IsRecording => isRecording;
        public string OutputFilePath => outputFilePath;

        private const string CsvHeader =
            "sample_index,elapsed_time_s," +
            "player_progress_m,ai_progress_m,distance_gap_m," +
            "player_lap,ai_lap," +
            "player_distance_on_lap_m,ai_distance_on_lap_m," +
            "player_speed_mps,player_forward_speed_mps," +
            "ai_speed_mps,ai_forward_speed_mps," +
            "time_gap_valid,signed_time_gap_s," +
            "raw_time_gap_s,reference_speed_mps," +
            "ai_target_speed_mps,rubber_band_multiplier," +
            "ai_is_recovering";

        private void Start()
        {
            if (startRecordingOnPlay)
                StartRecording();
        }

        private void LateUpdate()
        {
            if (!isRecording || writer == null)
                return;

            if (Time.time < nextSampleTime)
                return;

            nextSampleTime = Time.time + sampleInterval;

            WriteSample();

            if (writer != null && Time.time >= nextFlushTime)
            {
                writer.Flush();
                nextFlushTime = Time.time + flushInterval;
            }
        }

        public void StartRecording()
        {
            if (isRecording)
                return;

            if (!ReferencesAreValid())
                return;

            try
            {
                string outputDirectory = GetOutputDirectory();

                Directory.CreateDirectory(outputDirectory);

                string timestamp = DateTime.Now.ToString(
                    "yyyyMMdd_HHmmss_fff",
                    CultureInfo.InvariantCulture
                );

                outputFilePath = GetUniqueFilePath(
                    outputDirectory,
                    timestamp
                );

                writer = new StreamWriter(
                    outputFilePath,
                    false,
                    new UTF8Encoding(false)
                );

                writer.WriteLine(CsvHeader);
                writer.Flush();

                sampleIndex = 0;

                recordingStartTime = Time.time;
                nextSampleTime = Time.time;
                nextFlushTime = Time.time + flushInterval;

                isRecording = true;

                Debug.Log(
                    "Race metrics recording started: " + outputFilePath,
                    this
                );
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "RaceMetricsRecorder: could not start recording. "
                    + exception,
                    this
                );

                CloseWriter();
            }
        }

        public void StopRecording()
        {
            if (!isRecording && writer == null)
                return;

            string savedPath = outputFilePath;

            CloseWriter();

            if (!string.IsNullOrEmpty(savedPath))
            {
                Debug.Log(
                    "Race metrics recording saved: " + savedPath,
                    this
                );
            }
        }

        private bool ReferencesAreValid()
        {
            if (progressTracker == null ||
                gapCalculator == null ||
                rubberBandController == null ||
                playerVehicle == null ||
                aiVehicle == null ||
                aiFollower == null)
            {
                Debug.LogError(
                    "RaceMetricsRecorder: assign all references in Inspector.",
                    this
                );

                return false;
            }

            if (!progressTracker.IsReady)
            {
                Debug.LogError(
                    "RaceMetricsRecorder: RaceProgressTracker is not ready.",
                    this
                );

                return false;
            }

            return true;
        }

        private void WriteSample()
        {
            try
            {
                sampleIndex++;

                string[] values =
                {
                    sampleIndex.ToString(CultureInfo.InvariantCulture),

                    Format(Time.time - recordingStartTime),

                    Format(progressTracker.PlayerProgressMeters),
                    Format(progressTracker.AIProgressMeters),
                    Format(gapCalculator.DistanceGapMeters),

                    progressTracker.PlayerLapsCompleted.ToString(
                        CultureInfo.InvariantCulture
                    ),

                    progressTracker.AILapsCompleted.ToString(
                        CultureInfo.InvariantCulture
                    ),

                    Format(progressTracker.PlayerDistanceAlongRouteMeters),
                    Format(progressTracker.AIDistanceAlongRouteMeters),

                    Format(playerVehicle.SpeedMps),
                    Format(playerVehicle.ForwardSpeedMps),

                    Format(aiVehicle.SpeedMps),
                    Format(aiVehicle.ForwardSpeedMps),

                    gapCalculator.HasValidTimeGap ? "1" : "0",

                    Format(gapCalculator.SignedTimeGapSeconds),
                    Format(gapCalculator.RawTimeGapSeconds),
                    Format(gapCalculator.ReferenceSpeedMps),

                    Format(aiFollower.DesiredSpeedMps),

                    Format(rubberBandController.CurrentMultiplier),

                    aiFollower.IsRecovering ? "1" : "0"
                };

                writer.WriteLine(string.Join(",", values));
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "RaceMetricsRecorder: writing CSV failed. "
                    + exception,
                    this
                );

                StopRecording();
            }
        }

        private void CloseWriter()
        {
            isRecording = false;

            if (writer == null)
                return;

            try
            {
                writer.Flush();
                writer.Dispose();
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "RaceMetricsRecorder: error while closing CSV. "
                    + exception,
                    this
                );
            }
            finally
            {
                writer = null;
            }
        }

        private static string Format(float value)
        {
            return value.ToString(
                "F3",
                CultureInfo.InvariantCulture
            );
        }

        private static string GetUniqueFilePath(
            string directory,
            string timestamp)
        {
            string path = Path.Combine(
                directory,
                "race_telemetry_" + timestamp + ".csv"
            );

            int suffix = 1;

            while (File.Exists(path))
            {
                path = Path.Combine(
                    directory,
                    "race_telemetry_" + timestamp + "_" +
                    suffix.ToString(CultureInfo.InvariantCulture) + ".csv"
                );

                suffix++;
            }

            return path;
        }

        private static string GetOutputDirectory()
        {
#if UNITY_EDITOR
            DirectoryInfo unityProjectDirectory =
                Directory.GetParent(Application.dataPath);

            if (unityProjectDirectory != null &&
                unityProjectDirectory.Parent != null)
            {
                return Path.Combine(
                    unityProjectDirectory.Parent.FullName,
                    "results"
                );
            }
#endif

            return Path.Combine(
                Application.persistentDataPath,
                "RaceResults"
            );
        }

        private void OnDisable()
        {
            StopRecording();
        }

        private void OnApplicationQuit()
        {
            StopRecording();
        }
    }
}
