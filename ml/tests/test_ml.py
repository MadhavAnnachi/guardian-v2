"""Unit tests: ~/nh-venv/bin/python -m unittest tests/test_ml.py  (run from ml/)."""
import unittest

import jax
import jax.numpy as jnp
import numpy as np

from controller import FEATURES, RESIDUAL_MAX, mlp_apply, mlp_init, pid_init, rollout, to_jnp
from plant import DT, SHIFTED_RANGES, TRAIN_RANGES, ParamRanges, authority_from_age, plant_step, supervise
from scenarios import Impairment, apply_network, make_batch


class Physics(unittest.TestCase):
    def test_stable_at_extreme_parameters(self):
        # stiffest/lightest corner of BOTH ranges, held in the wall at full duty for 10 s
        for k, m, tau in ((600.0, 0.08, 0.008), (400.0, 0.08, 0.008), (50.0, 0.26, 0.055)):
            p = {"mass": m, "damping": 0.2, "stiffness": k, "wall": 0.3, "gain": 14.0, "tau_s": tau, "disturbance": 1.0}
            s = (jnp.float32(0.3), jnp.float32(0.0), jnp.float32(0.0))
            for _ in range(int(10 / DT)):
                s, fc = plant_step(s, 0.85, p, smooth=False)
            self.assertTrue(all(np.isfinite(float(v)) for v in s))
            self.assertLess(abs(float(s[1])), 1.0, "settles, no numerical blow-up")

    def test_soft_contact_approximates_hard(self):
        from plant import contact_force
        for x in (0.2, 0.35, 0.36, 0.5):
            self.assertAlmostEqual(float(contact_force(x, 0.35, 200.0, True)), float(contact_force(x, 0.35, 200.0, False)), delta=200 * 0.005)


class Supervisor(unittest.TestCase):
    def test_authority_matches_v1(self):
        self.assertEqual(float(authority_from_age(80.0)), 1.0)
        self.assertAlmostEqual(float(authority_from_age(165.0)), 0.5, places=6)
        self.assertEqual(float(authority_from_age(250.0)), 0.0)
        self.assertEqual(float(authority_from_age(300.0)), 0.0)

    def test_disarm_latches(self):
        applied, latched = jnp.float32(0.0), jnp.float32(0.0)
        for age in [10.0] * 5 + [300.0] + [10.0] * 50:
            applied, auth, latched = supervise(jnp.float32(0.8), applied, jnp.float32(age), latched)
        self.assertEqual(float(latched), 1.0)
        self.assertEqual(float(applied), 0.0)

    def test_slew_and_limit(self):
        applied, _, _ = supervise(jnp.float32(5.0), jnp.float32(0.0), jnp.float32(0.0), jnp.float32(0.0))
        self.assertAlmostEqual(float(applied), 0.08, places=6)


class Network(unittest.TestCase):
    def test_fixed_delay_age(self):
        rng = np.random.default_rng(0)
        r = np.ones((2, 500), np.float32)
        _, age = apply_network(rng, r, Impairment(100.0))
        self.assertTrue(np.all(age[:, 50:] >= 100.0 - 1e-3))
        self.assertTrue(np.all(age[:, 50:] <= 100.0 + 20.0 + 4.0 + 1e-3))

    def test_dropout_age_grows(self):
        rng = np.random.default_rng(0)
        _, age = apply_network(rng, np.ones((1, 750), np.float32), Impairment(0.0, dropout_at_s=1.0))
        self.assertGreater(age[0, -1], 1900.0)

    def test_target_is_never_from_the_future(self):
        b = make_batch(3, 8, 400, TRAIN_RANGES, [Impairment(150.0, 10.0, 0.05)])
        self.assertTrue(np.all(b["age_ms"] >= 150.0 - 1e-3))

    def test_delay_starts_late_when_requested(self):
        rng = np.random.default_rng(0)
        _, age = apply_network(rng, np.ones((2, 1000), np.float32), Impairment(300.0, start_s=1.0))
        self.assertTrue(np.all(age[:, 50:240] < 30.0))   # healthy before 1 s
        self.assertTrue(np.all(age[:, 400:] >= 300.0 - 1e-3))


class Model(unittest.TestCase):
    def test_no_privileged_features(self):
        for banned in ("stiffness", "force", "mass", "wall", "future", "r_true"):
            self.assertFalse(any(banned in f for f in FEATURES), banned)

    def test_residual_bounded(self):
        mlp = mlp_init(jax.random.PRNGKey(0), scale=50.0)
        x = jnp.asarray(np.random.default_rng(0).normal(0, 1e6, (256, len(FEATURES))), jnp.float32)
        self.assertLessEqual(float(jnp.max(jnp.abs(mlp_apply(mlp, x)))), RESIDUAL_MAX + 1e-7)

    def test_gradients_finite(self):
        b = to_jnp(make_batch(1, 8, 100, TRAIN_RANGES, [Impairment(50.0, 10.0, 0.01)]))
        norm = {"mean": jnp.zeros(len(FEATURES)), "std": jnp.ones(len(FEATURES))}
        def loss(m):
            return jnp.mean((rollout(pid_init(), m, norm, b, "G", True)["x"] - b["r_seen"].T) ** 2)
        g = jax.grad(loss)(mlp_init(jax.random.PRNGKey(1)))
        self.assertTrue(all(bool(jnp.all(jnp.isfinite(l["w"]))) for l in g))

    def test_controllers_share_identical_scenarios(self):
        b = make_batch(11, 4, 50, TRAIN_RANGES, [Impairment(100.0, 10.0, 0.01)])
        b2 = make_batch(11, 4, 50, TRAIN_RANGES, [Impairment(100.0, 10.0, 0.01)])
        for k in ("r_true", "r_seen", "age_ms"):
            np.testing.assert_array_equal(b[k], b2[k])


if __name__ == "__main__":
    unittest.main()
