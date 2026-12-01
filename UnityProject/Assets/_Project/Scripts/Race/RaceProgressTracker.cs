
using UnityEngine;
using GameAI.Track;

namespace GameAI.Race
{
    [DisallowMultipleComponent]
    public sealed class RaceProgressTracker : MonoBehaviour
    {
        [Header("References")]

        [SerializeField]
        private WaypointCircuit circuit;

        [SerializeField]
        private Transform player;

        [SerializeField]
        private Transform ai;

        [Header("Debug")]

        [SerializeField]
        private bool logProgress = true;

        [SerializeField, Min(0.1f)]
        private float debugLogInterval = 1f;

        // Данные одного сегмента маршрута.
        private struct RouteSegment
        {
            public Vector3 start;
            public Vector3 end;

            public float length;
            public float cumulativeStart;
        }

        // Текущее состояние прогресса автомобиля.
        private sealed class ProgressState
        {
            public bool initialized;

            public float distanceAlong;
            public float previousDistance;

            public float unwrappedDistance;

            public int lapsCompleted;
            public int segmentIndex;
        }

        private RouteSegment[] segments;

        private readonly ProgressState playerProgress = new ProgressState();

        private readonly ProgressState aiProgress = new ProgressState();

        private float totalLength;

        private float nextDebugLogTime;

        private bool isReady;
        private bool comparisonInitialized;

        // Начальное выравнивание прогресса,
        // если машины находятся по разные стороны линии старта
        private int playerComparisonLapOffset;
        private int aiComparisonLapOffset;

        public bool IsReady => isReady;

        public float TrackLengthMeters => totalLength;

        public float PlayerDistanceAlongRouteMeters => playerProgress.distanceAlong;

        public float AIDistanceAlongRouteMeters => aiProgress.distanceAlong;

        public int PlayerLapsCompleted => playerProgress.lapsCompleted;

        public int AILapsCompleted => aiProgress.lapsCompleted;

        // Положительное значение означает,
        // что бот впереди игрока
        public float PlayerProgressMeters => playerProgress.unwrappedDistance + playerComparisonLapOffset * totalLength;

        public float AIProgressMeters => aiProgress.unwrappedDistance + aiComparisonLapOffset * totalLength;

        public float SignedAIGapMeters => comparisonInitialized ? AIProgressMeters - PlayerProgressMeters : 0f;

        private void Awake()
        {
            if (circuit == null)
            {
                Debug.LogError(
                    "RaceProgressTracker: WaypointCircuit is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (player == null || ai == null)
            {
                Debug.LogError(
                    "RaceProgressTracker: Player or AI reference is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (player == ai)
            {
                Debug.LogError(
                    "RaceProgressTracker: Player and AI cannot be the same object.",
                    this
                );

                enabled = false;
                return;
            }

            if (!BuildRoute())
            {
                enabled = false;
                return;
            }

            isReady = true;

            Debug.Log(
                $"RaceProgressTracker initialized. " +
                $"Waypoints: {circuit.WaypointCount}, " +
                $"Track length: {totalLength:F2} m",
                this
            );
        }

        private void LateUpdate()
        {
            if (!isReady)
                return;

            // Вычисляем положение игрока на маршруте
            if (TryCalculateProgress(player.position, out float playerDistance, out int playerSegment))
            {
                UpdateProgressState(playerProgress,playerDistance,playerSegment);
            }

            // Вычисляем положение бота на маршруте
            if (TryCalculateProgress(ai.position,out float aiDistance,out int aiSegment))
            {
                UpdateProgressState(aiProgress,aiDistance,aiSegment);
            }

            // Один раз выравниваем начальные координаты машин
            // относительно линии начала маршрута
            if (!comparisonInitialized && playerProgress.initialized && aiProgress.initialized)
            {
                AlignInitialProgress();
            }

            LogProgress();
        }

        /// <summary>
        /// Создаёт внутреннее представление маршрута
        /// и вычисляет длину каждого сегмента
        /// </summary>
        private bool BuildRoute()
        {
            int waypointCount = circuit.WaypointCount;

            if (waypointCount < 2)
            {
                Debug.LogError(
                    "RaceProgressTracker: Not enough waypoints.",
                    this
                );

                return false;
            }

            int segmentCount = circuit.IsClosedLoop ? waypointCount : waypointCount - 1;

            segments = new RouteSegment[segmentCount];

            totalLength = 0f;

            for (int i = 0; i < segmentCount; i++)
            {
                Transform startWaypoint = circuit.GetWaypoint(i);

                Transform endWaypoint = circuit.GetWaypoint(i + 1);

                if (startWaypoint == null || endWaypoint == null)
                {
                    Debug.LogError(
                        $"RaceProgressTracker: Missing waypoint at segment {i}.",
                        this
                    );

                    return false;
                }

                Vector3 start = Flatten(startWaypoint.position);
                Vector3 end = Flatten(endWaypoint.position);

                float length = Vector3.Distance(start, end);

                segments[i] = new RouteSegment
                {
                    start = start,
                    end = end,
                    length = length,
                    cumulativeStart = totalLength
                };

                totalLength += length;
            }

            if (totalLength < 0.001f)
            {
                Debug.LogError(
                    "RaceProgressTracker: Route length is zero.",
                    this
                );

                return false;
            }

            return true;
        }

        /// <summary>
        /// Находит ближайший сегмент маршрута
        /// и вычисляет пройденное расстояние вдоль трассы
        /// </summary>
        private bool TryCalculateProgress(Vector3 position, out float distanceAlong, out int segmentIndex)
        {
            distanceAlong = 0f;
            segmentIndex = -1;

            Vector3 planarPosition = Flatten(position);

            float minDistanceSquared = float.PositiveInfinity;

            for (int i = 0; i < segments.Length; i++)
            {
                RouteSegment segment = segments[i];

                Vector3 direction = segment.end - segment.start;

                float lengthSquared = direction.sqrMagnitude;

                if (lengthSquared < 0.0001f)
                    continue;

                // Проекция автомобиля на текущий сегмент
                float t = Mathf.Clamp01(
                    Vector3.Dot(
                        planarPosition - segment.start,
                        direction
                    ) / lengthSquared
                );

                Vector3 projection = segment.start + direction * t;

                float distanceSquared = (planarPosition - projection).sqrMagnitude;

                if (distanceSquared < minDistanceSquared)
                {
                    minDistanceSquared = distanceSquared;

                    segmentIndex = i;

                    // Дистанция до начала сегмента
                    // плюс пройденная часть этого сегмента
                    distanceAlong = segment.cumulativeStart + segment.length * t;
                }
            }

            return segmentIndex >= 0;
        }

        /// <summary>
        /// Обновляет прогресс конкретного автомобиля
        /// </summary>
        private void UpdateProgressState(ProgressState state, float newDistance, int segmentIndex)
        {
            if (!state.initialized)
            {
                state.distanceAlong = newDistance;
                state.previousDistance = newDistance;

                state.unwrappedDistance = newDistance;

                state.segmentIndex = segmentIndex;
                state.lapsCompleted = 0;

                state.initialized = true;

                return;
            }

            float delta = newDistance - state.previousDistance;

            // Учитываем переход через начало замкнутого маршрута
            if (circuit.IsClosedLoop)
            {
                if (delta < -totalLength * 0.5f)
                {
                    delta += totalLength;

                    state.lapsCompleted++;
                }
                else if (delta > totalLength * 0.5f)
                {
                    delta -= totalLength;

                    state.lapsCompleted = Mathf.Max(0, state.lapsCompleted - 1);
                }
            }

            state.unwrappedDistance += delta;

            state.distanceAlong = newDistance;
            state.previousDistance = newDistance;

            state.segmentIndex = segmentIndex;
        }

        /// <summary>
        /// Выравнивает начальный прогресс автомобилей
        /// Это позволяет корректно сравнивать машины,
        /// даже если одна стоит перед линией старта,
        /// а другая уже пересекла её
        /// </summary>
        private void AlignInitialProgress()
        {
            float difference = aiProgress.unwrappedDistance - playerProgress.unwrappedDistance;

            if (circuit.IsClosedLoop)
            {
                if (difference > totalLength * 0.5f)
                {
                    aiComparisonLapOffset = -1;
                }
                else if (difference < -totalLength * 0.5f)
                {
                    playerComparisonLapOffset = -1;
                }
            }

            comparisonInitialized = true;
        }

        /// <summary>
        /// Выводит текущие показатели в Console
        /// </summary>
        private void LogProgress()
        {
            if (!logProgress)
                return;

            if (Time.time < nextDebugLogTime)
                return;

            nextDebugLogTime =
                Time.time + debugLogInterval;

            Debug.Log(
                $"RACE PROGRESS | " +
                $"Track: {totalLength:F1} m | " +
                $"Player: {playerProgress.distanceAlong:F1} m " +
                $"(Lap: {playerProgress.lapsCompleted}) | " +
                $"AI: {aiProgress.distanceAlong:F1} m " +
                $"(Lap: {aiProgress.lapsCompleted}) | " +
                $"AI gap: {SignedAIGapMeters:F1} m",
                this
            );
        }

        private static Vector3 Flatten(Vector3 position)
        {
            return new Vector3(position.x,0f,position.z);
        }
    }
}
