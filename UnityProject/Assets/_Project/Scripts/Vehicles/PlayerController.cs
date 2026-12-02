
using UnityEngine;

namespace GameAI.Vehicles
{
    [RequireComponent(typeof(VehicleController))]
    [DisallowMultipleComponent]
    public sealed class PlayerController : MonoBehaviour
    {
        private VehicleController vehicle;

        private void Awake()
        {
            vehicle = GetComponent<VehicleController>();
        }

        private void Update()
        {
            float steering = Input.GetAxisRaw("Horizontal");
            float vertical = Input.GetAxisRaw("Vertical");

            float throttle = Mathf.Max(0f, vertical);
            float brake = Mathf.Max(0f, -vertical);

            vehicle.SetInput(steering, throttle, brake);
        }

        private void OnDisable()
        {
            if (vehicle != null)
            {
                vehicle.SetInput(0f, 0f, 0f);
            }
        }
    }
}
