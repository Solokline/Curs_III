
using System.Collections;
using System.IO;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

using GameAI.AI;
using GameAI.Race;
using GameAI.Track;
using GameAI.Vehicles;

public class RaceTrackPlayModeTests
{
    private const string SceneName = "RaceTrack";

    private RaceMetricsRecorder recorder;
    private GameObject physicsTestCar;

    // SETUP
    [UnitySetUp]
    public IEnumerator LoadRaceTrack()
    {
        AsyncOperation loadOperation = SceneManager.LoadSceneAsync(SceneName,LoadSceneMode.Single);

        Assert.IsNotNull(loadOperation, "Could not load RaceTrack. Check Build Settings.");

        yield return loadOperation;
        yield return null;

        GameObject systems = GameObject.Find("Systems");

        Assert.IsNotNull(systems,"Systems object was not found.");

        recorder = systems.GetComponent<RaceMetricsRecorder>();

        Assert.IsNotNull(recorder,"RaceMetricsRecorder is missing from Systems.");

        // Останавливаем автоматическую запись
        // Отдельный тест проверит её самостоятельно
        recorder.StopRecording();
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (recorder != null)
            recorder.StopRecording();

        if (physicsTestCar != null)
            Object.Destroy(physicsTestCar);

        yield return null;
    }

    // TEST 1: SCENE INITIALIZATION
    [UnityTest]
    public IEnumerator RaceTrack_InitializesCoreSystems()
    {
        GameObject systems = GameObject.Find("Systems");
        GameObject player = GameObject.Find("PlayerCar");
        GameObject ai = GameObject.Find("AICar");
        GameObject waypointObject = GameObject.Find("Waypoints");

        Assert.IsNotNull(player);
        Assert.IsNotNull(ai);
        Assert.IsNotNull(waypointObject);

        WaypointCircuit circuit = waypointObject.GetComponent<WaypointCircuit>();

        RaceProgressTracker progress = systems.GetComponent<RaceProgressTracker>();

        RaceGapCalculator gap = systems.GetComponent<RaceGapCalculator>();

        RubberBandController rubberBand = systems.GetComponent<RubberBandController>();

        VehicleController playerVehicle = player.GetComponent<VehicleController>();

        VehicleController aiVehicle = ai.GetComponent<VehicleController>();

        WaypointFollower follower = ai.GetComponent<WaypointFollower>();

        Assert.IsNotNull(circuit);
        Assert.IsNotNull(progress);
        Assert.IsNotNull(gap);
        Assert.IsNotNull(rubberBand);
        Assert.IsNotNull(playerVehicle);
        Assert.IsNotNull(aiVehicle);
        Assert.IsNotNull(follower);

        Assert.GreaterOrEqual(circuit.WaypointCount, 4);
        Assert.IsTrue(circuit.IsClosedLoop);

        Assert.IsTrue(progress.enabled);
        Assert.IsTrue(gap.enabled);
        Assert.IsTrue(follower.enabled);

        yield return null;

        Assert.IsTrue(progress.IsReady,"RaceProgressTracker did not initialize.");

        Assert.Greater(progress.TrackLengthMeters,0f);
    }

    // TEST 2: AI MOVEMENT
    [UnityTest]
    public IEnumerator AI_MovesAlongWaypointCircuit()
    {
        GameObject ai = GameObject.Find("AICar");

        Assert.IsNotNull(ai);

        WaypointFollower follower = ai.GetComponent<WaypointFollower>();

        VehicleController vehicle = ai.GetComponent<VehicleController>();

        Assert.IsNotNull(follower);
        Assert.IsNotNull(vehicle);
        Assert.IsTrue(follower.enabled);

        Vector3 initialPosition = ai.transform.position;

        // Даем ИИ время начать движение
        yield return new WaitForSeconds(3f);

        float travelledDistance = Vector3.ProjectOnPlane(ai.transform.position - initialPosition,Vector3.up).magnitude;

        Assert.Greater(travelledDistance,0.5f,"AI vehicle did not move along the circuit.");

        Assert.Greater(vehicle.SpeedMps,0.1f,"AI vehicle has no physical speed.");
    }

    // TEST 3: RACE PROGRESS AND GAP
    [UnityTest]
    public IEnumerator RaceSystems_UpdateProgressAndGap()
    {
        GameObject systems = GameObject.Find("Systems");
        GameObject ai = GameObject.Find("AICar");

        RaceProgressTracker progress = systems.GetComponent<RaceProgressTracker>();

        RaceGapCalculator gap = systems.GetComponent<RaceGapCalculator>();

        float initialAIProgress = progress.AIProgressMeters;

        yield return new WaitForSeconds(2f);

        Assert.IsTrue(progress.IsReady);

        Assert.IsFalse(float.IsNaN(progress.AIProgressMeters));

        Assert.IsFalse(float.IsInfinity(progress.AIProgressMeters));

        Assert.Greater(progress.AIProgressMeters,initialAIProgress + 0.1f,"AI progress was not updated.");

        Assert.IsFalse(float.IsNaN(gap.DistanceGapMeters));
        Assert.IsFalse(float.IsInfinity(gap.DistanceGapMeters));

        if (gap.HasValidTimeGap)
        {
            Assert.IsFalse(float.IsNaN(gap.SignedTimeGapSeconds));

            Assert.IsFalse(float.IsInfinity(gap.SignedTimeGapSeconds));
        }

        Assert.IsNotNull(ai);
    }

    // TEST 4: RUBBER BAND INTEGRATION
    [UnityTest]
    public IEnumerator RubberBand_UpdatesFollowerMultiplier()
    {
        GameObject systems = GameObject.Find("Systems");
        GameObject ai = GameObject.Find("AICar");

        RubberBandController rubberBand = systems.GetComponent<RubberBandController>();

        WaypointFollower follower = ai.GetComponent<WaypointFollower>();

        Assert.IsNotNull(rubberBand);
        Assert.IsNotNull(follower);

        bool previousEnabledState = rubberBand.enabled;

        try
        {
            // Включаем контроллер даже в том случае,
            // если он был отключен для Baseline-тестов
            rubberBand.enabled = true;

            yield return new WaitForSeconds(1.5f);

            float multiplier = rubberBand.CurrentMultiplier;

            Assert.That(multiplier,Is.InRange(0.75f, 1.25f));

            Assert.That(follower.CurrentRubberBandSpeedMultiplier,Is.EqualTo(multiplier).Within(0.02f),"Rubber Band multiplier was not passed to WaypointFollower.");
        }
        finally
        {
            // Возвращаем состояние компонента,
            // которое было до начала теста
            rubberBand.enabled = previousEnabledState;
        }
    }

    // TEST 5: VEHICLE PHYSICS
    [UnityTest]
    public IEnumerator VehicleController_AcceleratesAndBrakes()
    {
        physicsTestCar = new GameObject("PhysicsTestCar");

        Rigidbody rb = physicsTestCar.AddComponent<Rigidbody>();

        rb.useGravity = false;
        rb.drag = 0f;
        rb.angularDrag = 0f;

        VehicleController vehicle = physicsTestCar.AddComponent<VehicleController>();

        Assert.IsNotNull(vehicle);

        // Проверяем разгон
        vehicle.SetInput(0f,1f,0f,false);

        yield return new WaitForSeconds(0.75f);

        float speedAfterAcceleration = vehicle.ForwardSpeedMps;

        Assert.Greater(speedAfterAcceleration,1f,"Vehicle did not accelerate.");

        // Проверяем торможение
        vehicle.SetInput(0f,0f,1f,false);

        yield return new WaitForSeconds(0.35f);

        float speedAfterBraking = vehicle.ForwardSpeedMps;

        Assert.Less(speedAfterBraking,speedAfterAcceleration,"Vehicle braking did not reduce speed.");
    }

    // TEST 6: TELEMETRY
    [UnityTest]
    public IEnumerator RaceMetricsRecorder_WritesCSV()
    {
        Assert.IsNotNull(recorder);

        recorder.StartRecording();

        Assert.IsTrue(recorder.IsRecording,"Telemetry recording did not start.");

        yield return new WaitForSeconds(0.45f);

        string outputPath = recorder.OutputFilePath;

        recorder.StopRecording();

        Assert.IsFalse(recorder.IsRecording);

        Assert.IsFalse(string.IsNullOrEmpty(outputPath));

        Assert.IsTrue(File.Exists(outputPath),"Telemetry CSV file was not created.");

        string[] lines = File.ReadAllLines(outputPath);

        Assert.GreaterOrEqual(lines.Length,2,"Telemetry CSV contains no data samples.");

        StringAssert.Contains("elapsed_time_s",lines[0]);

        StringAssert.Contains("signed_time_gap_s",lines[0]);

        // Тестовый CSV не должен оставаться
        // среди результатов реальных экспериментов
        File.Delete(outputPath);
    }
}
