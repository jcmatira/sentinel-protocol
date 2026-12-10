using UnityEngine;
using UnityEngine.Events;

namespace Unity.FPS.Game
{
    public abstract class ProjectileBase : MonoBehaviour
    {
        public GameObject Owner { get; private set; }
        public Vector3 InitialPosition { get; private set; }
        public Vector3 InitialDirection { get; private set; }
        public Vector3 InheritedMuzzleVelocity { get; private set; }
        public float InitialCharge { get; private set; }

        public UnityAction OnShoot;

        public void Shoot(WeaponController controller)
        {
            Owner = controller.Owner;
            InitialPosition = transform.position;
            InitialDirection = transform.forward;
            InheritedMuzzleVelocity = controller.MuzzleWorldVelocity;
            InitialCharge = controller.CurrentCharge;

            OnShoot?.Invoke();
        }

        /// <summary>
        /// Scales the damage this projectile deals. Called by <see cref="WeaponController"/>
        /// right after instantiation so weapons (bot weapons in particular) can carry a
        /// per-instance damage multiplier without mutating the shared projectile prefab.
        /// </summary>
        public virtual void ApplyDamageMultiplier(float multiplier)
        {
        }
    }
}