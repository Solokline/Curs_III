using UnityEngine;

namespace GameAI.Vehicles
{
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class VehicleController : MonoBehaviour
    {
        [Header("Engine Settings")]

        [SerializeField, Min(0f)]
        private float acceleration = 15f;

        [SerializeField, Min(0f)]
        private float maxSpeed = 35f;

        [SerializeField, Min(0f)]
        private float maxReverseSpeed = 8f;

        [SerializeField, Min(0f)]
        private float brakeDeceleration = 25f;

        [SerializeField, Min(0f)]
        private float rollingResistance = 0.2f;

        [Header("Steering Settings")]

        [SerializeField, Min(0f)]
        private float maxSteerDegreesPerSecond = 115f;

        [SerializeField, Min(0.1f)]
        private float steeringReferenceSpeed = 5f;

        [SerializeField, Min(0f)]
        private float lateralGrip = 10f;

        [SerializeField, Min(1f)]
        private float angularResponsiveness = 25f;

        private Rigidbody rb;

        private float steeringInput;
        private float throttleInput;
        private float brakeInput;

        private float recoveryReverseInput;

        private bool allowReverse = true;

        public float Acceleration => acceleration;
        public float MaxSpeed => maxSpeed;
        public float BrakeDeceleration => brakeDeceleration;
        public float MaxSteerDegreesPerSecond => maxSteerDegreesPerSecond;
        public float SteeringReferenceSpeed => steeringReferenceSpeed;
        public float LateralGrip => lateralGrip;
        public float LinearDrag => rb != null ? rb.drag : 0f;

        public float SpeedMps
        {
            get
            {
                if (rb == null)
                    return 0f;

                return Vector3.ProjectOnPlane(rb.velocity, Vector3.up).magnitude;
            }
        }

        public float ForwardSpeedMps
        {
            get
            {
                if (rb == null)
                    return 0f;

                Vector3 planarVelocity = Vector3.ProjectOnPlane(rb.velocity, Vector3.up);
                Vector3 forward = GetPlanarForward();

                return Vector3.Dot(planarVelocity, forward);
            }
        }

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.centerOfMass = new Vector3(0f, -0.2f, 0f);
        }

        /// <summary>
        /// Обычное управление автомобилем.
        /// steering: -1 ... 1
        /// throttle: 0 ... 1
        /// brake: 0 ... 1
        /// </summary>
        public void SetInput(float steering, float throttle, float brake, bool allowReverse = true)
        {
            steeringInput = Mathf.Clamp(steering, -1f, 1f);

            throttleInput = Mathf.Clamp01(throttle);
            brakeInput = Mathf.Clamp01(brake);

            this.allowReverse = allowReverse;

            // Обычная команда отменяет режим восстановления.
            recoveryReverseInput = 0f;
        }

        /// <summary>
        /// Специальная команда заднего хода
        /// для восстановления автомобиля.
        /// </summary>
        public void SetRecoveryInput(float steering, float reverseThrottle)
        {
            steeringInput = Mathf.Clamp(steering, -1f, 1f);

            throttleInput = 0f;
            brakeInput = 0f;

            recoveryReverseInput = Mathf.Clamp01(reverseThrottle);

            allowReverse = true;
        }

        private void FixedUpdate()
        {
            if (rb == null)
                return;

            Vector3 forward = GetPlanarForward();
            Vector3 right = GetPlanarRight();

            Vector3 planarVelocity = Vector3.ProjectOnPlane(rb.velocity, Vector3.up);
            float forwardSpeed = Vector3.Dot(planarVelocity, forward);
            float lateralSpeed = Vector3.Dot(planarVelocity, right);

            // РЕЖИМ ВОССТАНОВЛЕНИЯ
            if (recoveryReverseInput > 0.001f)
            {
                if (forwardSpeed > 0.1f)
                {
                    ApplyBraking(1f, forwardSpeed, forward);
                }
                else
                {
                    ApplyReverse(recoveryReverseInput, forwardSpeed, forward);
                }
            }
            // ТОРМОЖЕНИЕ И ЗАДНИЙ ХОД (тормоз имеет приоритет над газом)
            else if (brakeInput > 0.001f && brakeInput >= throttleInput)
            {
                if (forwardSpeed > 0.1f)
                {
                    ApplyBraking(brakeInput, forwardSpeed, forward);
                }
                else if (forwardSpeed < -0.1f)
                {
                    if (allowReverse && forwardSpeed > -maxReverseSpeed)
                    {
                        ApplyReverse(brakeInput, forwardSpeed, forward);
                    }
                    else if (!allowReverse)
                    {
                        ApplyBraking(brakeInput, forwardSpeed, forward);
                    }
                }
                else if (allowReverse)
                {
                    ApplyReverse(brakeInput, forwardSpeed, forward);
                }
                else
                {
                    // Полная остановка остаточного скольжения при запрете заднего хода
                    ApplyBraking(brakeInput, forwardSpeed, forward);
                }
            }
            // ОБЫЧНЫЙ РАЗГОН ВПЕРЁД
            else if (throttleInput > 0.001f)
            {
                if (forwardSpeed < -0.1f)
                {
                    ApplyBraking(throttleInput, forwardSpeed, forward);
                }
                else if (forwardSpeed < maxSpeed)
                {
                    float speedRoom = Mathf.Clamp01((maxSpeed - forwardSpeed) / 2f);
                    rb.AddForce(forward * (acceleration * throttleInput * speedRoom), ForceMode.Acceleration);
                }
                else
                {
                    // Мягкое гашение превышения максимальной скорости (например, после толчка)
                    rb.AddForce(-forward * ((forwardSpeed - maxSpeed) * 2f), ForceMode.Acceleration);
                }
            }
            // ЕСТЕСТВЕННОЕ ЗАМЕДЛЕНИЕ
            else
            {
                if (Mathf.Abs(forwardSpeed) > 0.05f)
                {
                    rb.AddForce(-forward * (forwardSpeed * rollingResistance), ForceMode.Acceleration);
                }
                else if (Mathf.Abs(forwardSpeed) > 0.001f)
                {
                    ApplyBraking(0.25f, forwardSpeed, forward);
                }
            }

            // УМЕНЬШЕНИЕ БОКОВОГО СКОЛЬЖЕНИЯ (с защитой от численной раскачки)
            float maxSafeGrip = 0.9f / Time.fixedDeltaTime;
            float effectiveGrip = Mathf.Min(lateralGrip, maxSafeGrip);
            rb.AddForce(-right * (lateralSpeed * effectiveGrip), ForceMode.Acceleration);

            // УПРАВЛЕНИЕ ПОВОРОТОМ ЧЕРЕЗ ANGULAR VELOCITY
            // Не конфликтует со столкновениями в PhysX и гасит закручивание после удара о барьер
            float absForwardSpeed = Mathf.Abs(forwardSpeed);
            float steeringFactor = Mathf.Clamp01(absForwardSpeed / steeringReferenceSpeed);
            float direction = absForwardSpeed > 0.05f ? Mathf.Sign(forwardSpeed) : 0f;

            float targetYawRateRad = steeringInput * maxSteerDegreesPerSecond * Mathf.Deg2Rad * steeringFactor * direction;

            Vector3 angVel = rb.angularVelocity;
            angVel.x = 0f;
            angVel.z = 0f;
            angVel.y = Mathf.MoveTowards(angVel.y, targetYawRateRad, angularResponsiveness * Time.fixedDeltaTime);
            rb.angularVelocity = angVel;
        }

        private Vector3 GetPlanarForward()
        {
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            return forward.sqrMagnitude > 0.0001f ? forward.normalized : transform.forward;
        }

        private Vector3 GetPlanarRight()
        {
            Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up);
            return right.sqrMagnitude > 0.0001f ? right.normalized : transform.right;
        }

        /// <summary>
        /// Разгон назад с ограничением максимальной скорости
        /// </summary>
        private void ApplyReverse(float input, float forwardSpeed, Vector3 forward)
        {
            if (forwardSpeed <= -maxReverseSpeed)
                return;

            float speedRoom = Mathf.Clamp01((maxReverseSpeed + forwardSpeed) / 2f);
            rb.AddForce(-forward * (acceleration * input * speedRoom), ForceMode.Acceleration);
        }

        /// <summary>
        /// Торможение без чрезмерного изменения скорости
        /// за один физический шаг
        /// </summary>
        private void ApplyBraking(float input, float forwardSpeed, Vector3 forward)
        {
            if (Mathf.Abs(forwardSpeed) < 0.001f)
                return;

            float requestedDeceleration = brakeDeceleration * input;
            float safeDeceleration = Mathf.Abs(forwardSpeed) / Time.fixedDeltaTime;
            float actualDeceleration = Mathf.Min(requestedDeceleration, safeDeceleration);

            rb.AddForce(-forward * (Mathf.Sign(forwardSpeed) * actualDeceleration), ForceMode.Acceleration);
        }
    }
}
