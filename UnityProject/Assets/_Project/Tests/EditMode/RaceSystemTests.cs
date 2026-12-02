
using System.Collections.Generic;
using System.Reflection;

using NUnit.Framework;
using UnityEngine;

using GameAI.AI;
using GameAI.Race;
using GameAI.Track;
using GameAI.Vehicles;

public class RaceSystemTests
{
    private readonly List<GameObject> createdObjects = new List<GameObject>();

    // TEST CLEANUP
    [TearDown]
    public void TearDown()
    {
        for (int i = createdObjects.Count - 1; i >= 0; i--)
        {
            if (createdObjects[i] != null)
                Object.DestroyImmediate(createdObjects[i]);
        }

        createdObjects.Clear();
    }

    private GameObject CreateObject(string objectName)
    {
        GameObject go = new GameObject(objectName);

        go.SetActive(false);

        createdObjects.Add(go);

        return go;
    }

    // TEST HELPERS
    private WaypointCircuit CreateCircuit(bool closedLoop = true)
    {
        GameObject go = CreateObject("TestCircuit");

        WaypointCircuit circuit =
            go.AddComponent<WaypointCircuit>();

        SetField(circuit, "closedLoop", closedLoop);

        CreateWaypoint(go.transform, "WP_00", new Vector3(0, 0, 0));
        CreateWaypoint(go.transform, "WP_01", new Vector3(10, 0, 0));
        CreateWaypoint(go.transform, "WP_02", new Vector3(10, 0, 10));
        CreateWaypoint(go.transform, "WP_03", new Vector3(0, 0, 10));

        InvokePrivate(circuit, "Awake");

        return circuit;
    }

    private void CreateWaypoint(Transform parent,string waypointName, Vector3 position)
    {
        GameObject waypoint = new GameObject(waypointName);

        waypoint.transform.SetParent(parent);
        waypoint.transform.position = position;
    }

    private RaceProgressTracker CreateProgressTracker(WaypointCircuit circuit,Transform player,Transform ai)
    {
        GameObject go = CreateObject("TestProgressTracker");

        RaceProgressTracker tracker = go.AddComponent<RaceProgressTracker>();

        SetField(tracker, "circuit", circuit);
        SetField(tracker, "player", player);
        SetField(tracker, "ai", ai);
        SetField(tracker, "logProgress", false);

        InvokePrivate(tracker, "Awake");

        Assert.IsTrue(tracker.IsReady, "RaceProgressTracker failed to initialize.");

        return tracker;
    }

    private VehicleController CreateVehicle(string name,Vector3 position,float forwardSpeed)
    {
        GameObject go = CreateObject(name);

        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(Vector3.right);

        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false;

        VehicleController vehicle = go.AddComponent<VehicleController>();

        InvokePrivate(vehicle, "Awake");

        rb.velocity = Vector3.right * forwardSpeed;

        return vehicle;
    }

    private RaceGapCalculator CreateGapCalculator(RaceProgressTracker tracker,VehicleController player,VehicleController ai)
    {
        GameObject go = CreateObject("TestGapCalculator");

        RaceGapCalculator calculator = go.AddComponent<RaceGapCalculator>();

        SetField(calculator, "progressTracker", tracker);
        SetField(calculator, "playerVehicle", player);
        SetField(calculator, "aiVehicle", ai);
        SetField(calculator, "logGap", false);

        InvokePrivate(calculator, "Awake");

        return calculator;
    }

    // REFLECTION HELPERS
    private static void SetField(object target,string fieldName,object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName,BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.IsNotNull(field,$"Field '{fieldName}' was not found.");

        field.SetValue(target, value);
    }

    private static T GetField<T>(object target,string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName,BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.IsNotNull(field);

        return (T)field.GetValue(target);
    }

    private static void SetAutoProperty(object target, string propertyName,object value)
    {
        SetField(target,$"<{propertyName}>k__BackingField",value);
    }

    private static void InvokePrivate(object target,string methodName)
    {
        MethodInfo method = target.GetType().GetMethod(methodName,BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.IsNotNull(method,$"Method '{methodName}' was not found.");

        method.Invoke(target, null);
    }

    // RACE PROGRESS TRACKER TESTS
    [Test]
    public void ProgressTracker_CalculatesTrackLength()
    {
        WaypointCircuit circuit = CreateCircuit(true);

        Transform player = CreateObject("Player").transform;
        Transform ai = CreateObject("AI").transform;

        RaceProgressTracker tracker = CreateProgressTracker(circuit, player, ai);

        Assert.AreEqual(40f, tracker.TrackLengthMeters,0.01f);
    }

    [Test]
    public void ProgressTracker_CalculatesSignedProgressGap()
    {
        WaypointCircuit circuit = CreateCircuit(true);

        Transform player = CreateObject("Player").transform;
        Transform ai = CreateObject("AI").transform;

        player.position = new Vector3(2f, 0f, 0f);
        ai.position = new Vector3(7f, 0f, 0f);

        RaceProgressTracker tracker =
            CreateProgressTracker(circuit, player, ai);

        InvokePrivate(tracker, "LateUpdate");

        Assert.AreEqual(2f,tracker.PlayerProgressMeters,0.01f);

        Assert.AreEqual(7f,tracker.AIProgressMeters,0.01f);

        Assert.AreEqual(5f,tracker.SignedAIGapMeters,0.01f);
    }

    [Test]
    public void ProgressTracker_IncrementsLapAfterCrossingStart()
    {
        WaypointCircuit circuit = CreateCircuit(true);

        Transform player = CreateObject("Player").transform;
        Transform ai = CreateObject("AI").transform;

        player.position = new Vector3(0f, 0f, 1f);
        ai.position = new Vector3(0f, 0f, 1f);

        RaceProgressTracker tracker = CreateProgressTracker(circuit, player, ai);

        InvokePrivate(tracker, "LateUpdate");

        Assert.AreEqual(0, tracker.AILapsCompleted);

        ai.position = new Vector3(1f, 0f, 0f);

        InvokePrivate(tracker, "LateUpdate");

        Assert.AreEqual(1, tracker.AILapsCompleted);

        Assert.AreEqual(1f,tracker.AIDistanceAlongRouteMeters, 0.01f);

        Assert.AreEqual(41f,tracker.AIProgressMeters,0.01f);
    }

    [Test]
    public void ProgressTracker_OpenCircuit_ExcludesClosingSegment()
    {
        WaypointCircuit circuit = CreateCircuit(false);

        Transform player = CreateObject("Player").transform;
        Transform ai = CreateObject("AI").transform;

        RaceProgressTracker tracker = CreateProgressTracker(circuit, player, ai);

        Assert.AreEqual(30f,tracker.TrackLengthMeters,0.01f);
    }

    // RACE GAP CALCULATOR TESTS
    [Test]
    public void GapCalculator_UsesPlayerSpeed_WhenAIIsAhead()
    {
        WaypointCircuit circuit = CreateCircuit();

        Transform playerTransform = CreateObject("Player").transform;

        Transform aiTransform = CreateObject("AI").transform;

        playerTransform.position = new Vector3(2f, 0f, 0f);
        aiTransform.position = new Vector3(8f, 0f, 0f);

        VehicleController player = CreateVehicle("PlayerVehicle",playerTransform.position,10f);

        VehicleController ai = CreateVehicle("AIVehicle",aiTransform.position,8f);

        RaceProgressTracker tracker =CreateProgressTracker(circuit,playerTransform,aiTransform);

        InvokePrivate(tracker, "LateUpdate");

        RaceGapCalculator calculator = CreateGapCalculator(tracker, player, ai);

        InvokePrivate(calculator, "LateUpdate");

        Assert.IsTrue(calculator.HasValidTimeGap);

        Assert.AreEqual(6f,calculator.DistanceGapMeters,0.01f);

        Assert.AreEqual(10f,calculator.ReferenceSpeedMps,0.01f);

        Assert.AreEqual(0.6f,calculator.RawTimeGapSeconds,0.01f);
    }

    [Test]
    public void GapCalculator_UsesAISpeed_WhenAIIsBehind()
    {
        WaypointCircuit circuit = CreateCircuit();

        Transform playerTransform = CreateObject("Player").transform;

        Transform aiTransform = CreateObject("AI").transform;

        playerTransform.position = new Vector3(8f, 0f, 0f);
        aiTransform.position = new Vector3(2f, 0f, 0f);

        VehicleController player = CreateVehicle("PlayerVehicle",playerTransform.position,10f);

        VehicleController ai = CreateVehicle("AIVehicle",aiTransform.position,12f);

        RaceProgressTracker tracker = CreateProgressTracker(circuit,playerTransform,aiTransform);

        InvokePrivate(tracker, "LateUpdate");

        RaceGapCalculator calculator = CreateGapCalculator(tracker, player, ai);

        InvokePrivate(calculator, "LateUpdate");

        Assert.IsTrue(calculator.HasValidTimeGap);

        Assert.AreEqual(-6f, calculator.DistanceGapMeters,0.01f);

        Assert.AreEqual(12f,calculator.ReferenceSpeedMps,0.01f);

        Assert.AreEqual(-0.5f,calculator.RawTimeGapSeconds,0.01f);
    }

    [Test]
    public void GapCalculator_InvalidatesGap_WhenTrailingVehicleMovesTooSlowly()
    {
        WaypointCircuit circuit = CreateCircuit();

        Transform playerTransform = CreateObject("Player").transform;

        Transform aiTransform = CreateObject("AI").transform;

        playerTransform.position = new Vector3(2f, 0f, 0f);
        aiTransform.position = new Vector3(8f, 0f, 0f);

        VehicleController player = CreateVehicle("PlayerVehicle",playerTransform.position,1.5f);

        VehicleController ai = CreateVehicle("AIVehicle",aiTransform.position,10f);

        RaceProgressTracker tracker =CreateProgressTracker(circuit,playerTransform,aiTransform);

        InvokePrivate(tracker, "LateUpdate");

        RaceGapCalculator calculator = CreateGapCalculator(tracker, player, ai);

        InvokePrivate(calculator, "LateUpdate");

        Assert.IsFalse(calculator.HasValidTimeGap);

        Assert.AreEqual(0f,calculator.SignedTimeGapSeconds,0.001f);
    }

    [Test]
    public void GapCalculator_ReturnsZero_WhenVehiclesAreClose()
    {
        WaypointCircuit circuit = CreateCircuit();

        Transform playerTransform = CreateObject("Player").transform;

        Transform aiTransform = CreateObject("AI").transform;

        playerTransform.position = new Vector3(5f, 0f, 0f);
        aiTransform.position = new Vector3(5.2f, 0f, 0f);

        VehicleController player = CreateVehicle("PlayerVehicle",playerTransform.position,0f);

        VehicleController ai = CreateVehicle("AIVehicle",aiTransform.position,0f);

        RaceProgressTracker tracker =CreateProgressTracker(circuit,playerTransform,aiTransform);

        InvokePrivate(tracker, "LateUpdate");

        RaceGapCalculator calculator = CreateGapCalculator(tracker, player, ai);

        InvokePrivate(calculator, "LateUpdate");

        Assert.IsTrue(calculator.HasValidTimeGap);

        Assert.AreEqual(0f,calculator.SignedTimeGapSeconds,0.001f);
    }

    // RUBBER BAND CONTROLLER TESTS
    private RubberBandController CreateRubberController(out RaceGapCalculator gap,out WaypointFollower follower)
    {
        GameObject gapObject = CreateObject("TestGapCalculator");

        gap = gapObject.AddComponent<RaceGapCalculator>();

        GameObject followerObject = CreateObject("TestWaypointFollower");

        followerObject.AddComponent<Rigidbody>();
        followerObject.AddComponent<VehicleController>();

        follower = followerObject.AddComponent<WaypointFollower>();

        GameObject controllerObject = CreateObject("TestRubberBandController");

        RubberBandController controller = controllerObject.AddComponent<RubberBandController>();

        SetField(controller, "gapCalculator", gap);
        SetField(controller, "aiFollower", follower);
        SetField(controller, "logController", false);

        InvokePrivate(controller, "Awake");

        return controller;
    }

    private void SetGap(RaceGapCalculator gap, bool isValid, float timeGap, float distanceGap)
    {
        SetAutoProperty(gap, "HasValidTimeGap", isValid);
        SetAutoProperty(gap, "SignedTimeGapSeconds", timeGap);
        SetAutoProperty(gap, "DistanceGapMeters", distanceGap);
    }

    [TestCase(1.5f, 0.8f)]
    [TestCase(0.8f, 0.91f)]
    [TestCase(-1.5f, 1.25f)]
    [TestCase(0f, 1f)]
    public void RubberBand_ChoosesCorrectMultiplier(float timeGap,float expectedMultiplier)
    {
        RaceGapCalculator gap;
        WaypointFollower follower;

        RubberBandController controller = CreateRubberController(out gap, out follower);

        SetGap(gap, true, timeGap, 0f);

        InvokePrivate(controller, "LateUpdate");

        float actualMultiplier = GetField<float>(controller,"lastTargetMultiplier");

        Assert.AreEqual(expectedMultiplier,actualMultiplier,0.001f);
    }

    [Test]
    public void RubberBand_UsesFallback_WhenAIIsFarAheadAndTimeGapInvalid()
    {
        RaceGapCalculator gap;
        WaypointFollower follower;

        RubberBandController controller = CreateRubberController(out gap, out follower);

        SetGap(gap, false, 0f, 9f);

        InvokePrivate(controller, "LateUpdate");

        Assert.AreEqual(0.75f,GetField<float>(controller, "lastTargetMultiplier"),0.001f);
    }

    [Test]
    public void RubberBand_DoesNotUseFallback_WhenDistanceIsBelowThreshold()
    {
        RaceGapCalculator gap;
        WaypointFollower follower;

        RubberBandController controller = CreateRubberController(out gap, out follower);

        SetGap(gap, false, 0f, 8f);

        InvokePrivate(controller, "LateUpdate");

        Assert.AreEqual(1f,GetField<float>(controller, "lastTargetMultiplier"),0.001f);
    }

    [Test]
    public void RubberBand_FollowerMultiplier_IsClamped()
    {
        RaceGapCalculator gap;
        WaypointFollower follower;

        CreateRubberController(out gap, out follower);

        follower.SetRubberBandSpeedMultiplier(0.1f);

        Assert.AreEqual(0.75f,follower.CurrentRubberBandSpeedMultiplier,0.001f);

        follower.SetRubberBandSpeedMultiplier(2f);

        Assert.AreEqual(1.25f,follower.CurrentRubberBandSpeedMultiplier,0.001f);
    }

    [Test]
    public void RubberBand_OnDisable_ResetsFollowerMultiplier()
    {
        RaceGapCalculator gap;
        WaypointFollower follower;

        RubberBandController controller = CreateRubberController(out gap, out follower);

        follower.SetRubberBandSpeedMultiplier(1.2f);

        InvokePrivate(controller, "OnDisable");

        Assert.AreEqual(1f,follower.CurrentRubberBandSpeedMultiplier,0.001f);
    }
}
