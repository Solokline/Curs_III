
using UnityEngine;
using GameAI.Vehicles;

namespace GameAI.Race
{
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class RaceGapCalculator : MonoBehaviour
    {
        [Header("References")]

        [SerializeField]
        private RaceProgressTracker progressTracker;

        [SerializeField]
        private VehicleController playerVehicle;

        [SerializeField]
        private VehicleController aiVehicle;

        [Header("Calculation Settings")]

        [SerializeField, Min(0.1f)]
        private float minimumMovingSpeed = 2f;

        [SerializeField, Min(0.01f)]
        private float zeroGapThreshold = 0.5f;

        [SerializeField, Min(0.01f)]
        private float speedSmoothingTime = 0.5f;

        [SerializeField, Min(0.01f)]
        private float gapSmoothingTime = 0.5f;

        [Header("Debug")]

        [SerializeField]
        private bool logGap = true;

        [SerializeField, Min(0.1f)]
        private float debugLogInterval = 1f;

        private float nextDebugLogTime;

        private float filteredReferenceSpeed;
        private float filteredTimeGap;

        private bool speedFilterInitialized;
        private bool gapFilterInitialized;

        private VehicleController previousTrailingVehicle;

        // Положительное значение означает,
        // что бот впереди игрока
        public float DistanceGapMeters { get; private set; }

        // Приблизительная разница во времени в секундах
        public float SignedTimeGapSeconds { get; private set; }

        // Разница времени без сглаживания
        public float RawTimeGapSeconds { get; private set; }

        public float ReferenceSpeedMps { get; private set; }

        public bool HasValidTimeGap { get; private set; }

        public bool IsAIAhead => DistanceGapMeters > 0f;

        private void Awake()
        {
            if (progressTracker == null)
            {
                Debug.LogError(
                    "RaceGapCalculator: RaceProgressTracker is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (playerVehicle == null || aiVehicle == null)
            {
                Debug.LogError(
                    "RaceGapCalculator: Vehicle references are missing.",
                    this
                );

                enabled = false;
                return;
            }

            Debug.Log(
                "RaceGapCalculator initialized.",
                this
            );
        }

        private void LateUpdate()
        {
            if (!progressTracker.IsReady)
                return;

            // Получаем разницу прогресса вдоль трассы
            DistanceGapMeters = progressTracker.SignedAIGapMeters;

            // Если машины практически рядом,
            // считаем разницу времени нулевой
            if (Mathf.Abs(DistanceGapMeters) <= zeroGapThreshold)
            {
                RawTimeGapSeconds = 0f;
                SignedTimeGapSeconds = 0f;
                ReferenceSpeedMps = 0f;

                HasValidTimeGap = true;

                speedFilterInitialized = false;
                gapFilterInitialized = false;
                previousTrailingVehicle = null;

                LogGap();
                return;
            }

            // Определяем машину, которая находится позади
            VehicleController trailingVehicle = DistanceGapMeters > 0f ? playerVehicle : aiVehicle;

            // Используем скорость движения вперёд
            // Движение задним ходом не учитывается
            float currentSpeed = Mathf.Max(0f, trailingVehicle.ForwardSpeedMps);

            // При слишком маленькой скорости
            // оценка временного разрыва ненадёжна
            if (currentSpeed < minimumMovingSpeed)
            {
                HasValidTimeGap = false;

                RawTimeGapSeconds = 0f;
                SignedTimeGapSeconds = 0f;

                ReferenceSpeedMps = currentSpeed;

                speedFilterInitialized = false;
                gapFilterInitialized = false;
                previousTrailingVehicle = trailingVehicle;

                LogGap();
                return;
            }

            // Если отстающая машина изменилась,
            // начинаем сглаживание заново
            if (previousTrailingVehicle != trailingVehicle || !speedFilterInitialized)
            {
                filteredReferenceSpeed = currentSpeed;
                speedFilterInitialized = true;

                gapFilterInitialized = false;

                previousTrailingVehicle = trailingVehicle;
            }
            else
            {
                float speedAlpha = 1f - Mathf.Exp(-Time.deltaTime / speedSmoothingTime);

                filteredReferenceSpeed = Mathf.Lerp(filteredReferenceSpeed, currentSpeed, speedAlpha);
            }

            ReferenceSpeedMps = filteredReferenceSpeed;

            // Рассчитываем первоначальную оценку времени
            RawTimeGapSeconds = DistanceGapMeters / Mathf.Max(ReferenceSpeedMps, minimumMovingSpeed);

            // Сглаживаем изменение временного разрыва
            if (!gapFilterInitialized)
            {
                filteredTimeGap = RawTimeGapSeconds;
                gapFilterInitialized = true;
            }
            else
            {
                float gapAlpha = 1f - Mathf.Exp(-Time.deltaTime / gapSmoothingTime
                );

                filteredTimeGap = Mathf.Lerp( filteredTimeGap,RawTimeGapSeconds,gapAlpha);
            }

            SignedTimeGapSeconds = filteredTimeGap;

            HasValidTimeGap = true;

            LogGap();
        }

        /// <summary>
        /// Выводит текущие показатели временного разрыва
        /// </summary>
        private void LogGap()
        {
            if (!logGap)
                return;

            if (Time.time < nextDebugLogTime)
                return;

            nextDebugLogTime = Time.time + debugLogInterval;

            if (HasValidTimeGap)
            {
                Debug.Log(
                    $"RACE GAP | " +
                    $"Distance: {DistanceGapMeters:+0.0;-0.0;0.0} m | " +
                    $"Time: {SignedTimeGapSeconds:+0.00;-0.00;0.00} s | " +
                    $"Raw: {RawTimeGapSeconds:+0.00;-0.00;0.00} s | " +
                    $"Reference speed: {ReferenceSpeedMps:F1} m/s",
                    this
                );
            }
            else
            {
                Debug.Log(
                    $"RACE GAP | " +
                    $"Distance: {DistanceGapMeters:+0.0;-0.0;0.0} m | " +
                    $"Time: N/A | " +
                    $"Trailing vehicle speed is too low.",
                    this
                );
            }
        }
    }
}
