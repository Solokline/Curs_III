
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
        private float brakeDeceleration = 22f;

        [SerializeField, Min(0f)]
        private float rollingResistance = 0.2f;

        [Header("Steering Settings")]

        [SerializeField, Min(0f)]
        private float maxSteerDegreesPerSecond = 100f;

        [SerializeField, Min(0.1f)]
        private float steeringReferenceSpeed = 6f;

        [SerializeField, Min(0f)]
        private float lateralGrip = 5f;

        private Rigidbody rb;

        private float steeringInput;
        private float throttleInput;
        private float brakeInput;

        private float recoveryReverseInput;

        private bool allowReverse = true;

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

                return Vector3.Dot(planarVelocity, transform.forward);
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

            Vector3 planarVelocity = Vector3.ProjectOnPlane(rb.velocity, Vector3.up);

            float forwardSpeed = Vector3.Dot(planarVelocity, transform.forward);

            //РЕЖИМ ВОССТАНОВЛЕНИЯ
            if (recoveryReverseInput > 0.001f)
            {
                // Сначала полностью останавливаем
                // автомобиль, если он ещё движется вперёд
                if (forwardSpeed > 0.1f)
                {
                    ApplyBraking(1f, forwardSpeed);
                }
                else
                {
                    ApplyReverse(recoveryReverseInput,forwardSpeed);
                }
            }

            // ОБЫЧНЫЙ РАЗГОН ВПЕРЁД
            else if (throttleInput > 0.001f)
            {
                if (forwardSpeed < -0.1f)
                {
                    ApplyBraking(throttleInput, forwardSpeed);
                }
                else if (forwardSpeed < maxSpeed)
                {
                    float speedRoom = Mathf.Clamp01((maxSpeed - forwardSpeed) / 2f);

                    rb.AddForce(transform.forward * acceleration * throttleInput * speedRoom, ForceMode.Acceleration);
                }
            }

            // ОБЫЧНОЕ ТОРМОЖЕНИЕ И ЗАДНИЙ ХОД ИГРОКА
            else if (brakeInput > 0.001f)
            {
                if (forwardSpeed > 0.1f)
                {
                    ApplyBraking(brakeInput, forwardSpeed);
                }
                else if (forwardSpeed < -0.1f)
                {
                    if (allowReverse && forwardSpeed > -maxReverseSpeed)
                    {
                        ApplyReverse(brakeInput, forwardSpeed);
                    }
                    else
                    {
                        ApplyBraking(brakeInput, forwardSpeed);
                    }
                }
                else if (allowReverse)
                {
                    ApplyReverse(brakeInput,forwardSpeed);
                }
            }

            // ЕСТЕСТВЕННОЕ ЗАМЕДЛЕНИЕ
            else
            {
                rb.AddForce(-transform.forward * forwardSpeed * rollingResistance, ForceMode.Acceleration);
            }

            // УМЕНЬШЕНИЕ БОКОВОГО СКОЛЬЖЕНИЯ
            Vector3 lateralVelocity = Vector3.Project(planarVelocity,transform.right);

            rb.AddForce(-lateralVelocity * lateralGrip,ForceMode.Acceleration);

            // УПРАВЛЕНИЕ ПОВОРОТОМ
            float steeringFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / steeringReferenceSpeed
            );

            float direction = Mathf.Abs(forwardSpeed) > 0.05f ? Mathf.Sign(forwardSpeed) : 0f;

            float yawDelta = steeringInput * maxSteerDegreesPerSecond * steeringFactor * direction * Time.fixedDeltaTime;

            if (Mathf.Abs(yawDelta) > 0.0001f)
            {
                rb.MoveRotation(rb.rotation * Quaternion.Euler(0f, yawDelta, 0f));
            }
        }

        /// <summary>
        /// Разгон назад с ограничением максимальной скорости
        /// </summary>
        private void ApplyReverse(float input,float forwardSpeed)
        {
            if (forwardSpeed <= -maxReverseSpeed)
                return;

            float speedRoom = Mathf.Clamp01((maxReverseSpeed + forwardSpeed) / 2f);

            rb.AddForce(-transform.forward * acceleration * input * speedRoom, ForceMode.Acceleration);
        }

        /// <summary>
        /// Торможение без чрезмерного изменения скорости
        /// за один физический шаг
        /// </summary>
        private void ApplyBraking(float input,float forwardSpeed)
        {
            if (Mathf.Abs(forwardSpeed) < 0.001f)
                return;

            float requestedDeceleration = brakeDeceleration * input;

            float safeDeceleration = Mathf.Abs(forwardSpeed) / Time.fixedDeltaTime;

            float actualDeceleration = Mathf.Min(requestedDeceleration, safeDeceleration);

            rb.AddForce(-transform.forward * Mathf.Sign(forwardSpeed) * actualDeceleration,ForceMode.Acceleration);
        }
    }
}
