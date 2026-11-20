from __future__ import annotations

import copy
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools" / "graphics"))

from gearwright_graphics.animation import apply_animation
from gearwright_graphics.geometry import triangles
from gearwright_graphics.live_mesh import PreparedMesh

try:
    from gearwright_graphics.live_view import LiveModelViewport
except ModuleNotFoundError as exc:
    if exc.name != "PySide6":
        raise
    LiveModelViewport = None


def animated_shape():
    return {
        "textureWidth": 32, "textureHeight": 16,
        "textureSizes": {"glass": [64, 32]},
        "elements": [{
            "name": "pivot", "from": [8, 4, 6], "to": [8, 4, 6],
            "rotationOrigin": [2, 3, 4], "rotationY": 25,
            "children": [{
                "name": "arm", "from": [-2, 0, -1], "to": [2, 8, 1],
                "rotationOrigin": [0, 1, 0], "rotationX": 12,
                "scaleX": -1.5, "scaleY": .7, "scaleZ": 1.2,
                "faces": {
                    "north": {"texture": "#wood", "uv": [1, 2, 8, 12], "rotation": 90},
                    "east": {"texture": "#metal", "glow": 80},
                    "up": {"texture": "#wood", "enabled": False},
                },
                "children": [{
                    "name": "glass", "from": [0, 2, 0], "to": [3, 6, .2],
                    "renderPass": 1, "_ghostOpacity": .25,
                    "faces": {"north": {"texture": "#glass"}},
                }],
            }],
        }, {
            "name": "base", "from": [-2, -1, -2], "to": [2, 0, 2],
            "faces": {"up": {"texture": "#wood"}},
        }],
        "animations": [{
            "code": "turn", "quantityframes": 10,
            "keyframes": [
                {"frame": 0, "elements": {
                    "pivot": {"rotationY": 170, "rotShortestDistanceY": True},
                    "arm": {"offsetY": 0, "rotationX": 10},
                }},
                {"frame": 9, "elements": {
                    "pivot": {"rotationY": -170, "rotShortestDistanceY": True},
                    "arm": {"offsetY": 3, "rotationX": 50},
                }},
            ],
        }, {
            "code": "lift", "quantityframes": 5,
            "keyframes": [{"frame": 0, "elements": {"pivot": {"offsetZ": 6}}}],
        }],
    }


class PreparedMeshTests(unittest.TestCase):
    def assert_pose_matches(self, shape, mesh, code, frame):
        mesh.set_pose(code, frame)
        posed = apply_animation(shape, code, frame, mode="loop") if code else shape
        expected = triangles(posed)
        for index, original in enumerate(mesh.triangle_order):
            triangle = expected[original]
            rows = mesh.rows[index * 3:index * 3 + 3]
            np.testing.assert_allclose(rows[:, :3], triangle.vertices, atol=2e-7)
            np.testing.assert_allclose(rows[:, 3:5], triangle.uvs, atol=2e-7)
            np.testing.assert_allclose(rows[:, 5:8], np.tile(triangle.normal, (3, 1)), atol=2e-7)
            np.testing.assert_allclose(rows[:, 8], triangle.glow / 255, atol=2e-7)
            np.testing.assert_allclose(rows[:, 9], triangle.opacity, atol=2e-7)
            np.testing.assert_allclose(mesh.centers[index], triangle.vertices.mean(axis=0), atol=2e-7)

    def test_nested_poses_match_renderer_across_fractional_wrapped_and_switched_frames(self):
        shape = animated_shape()
        original = copy.deepcopy(shape)
        mesh = PreparedMesh(shape)
        for code, frame in [("", 0), ("turn", 0), ("turn", 4.5), ("turn", 9.8),
                            ("turn", 10), ("turn", -2.5), ("lift", 1), ("", 0)]:
            with self.subTest(code=code, frame=frame):
                self.assert_pose_matches(shape, mesh, code, frame)
        self.assertEqual(original, shape)

    def test_pascal_case_inputs_and_degenerate_faces_match(self):
        shape = {
            "Elements": [{"Name": "flat", "From": [1, 2, 3], "To": [1, 4, 3],
                          "RotationZ": 50, "Faces": {"north": {"Texture": "#wood"}}}],
            "Animations": [{"Code": "move", "QuantityFrames": 8, "Keyframes": [
                {"Frame": 0, "Elements": {"flat": {"offsetX": 3}}},
                {"Frame": 7, "Elements": {"flat": {"offsetX": 6}}},
            ]}],
        }
        self.assert_pose_matches(shape, PreparedMesh(shape), "move", 3.5)

    def test_pose_updates_reuse_storage_and_never_rebuild_topology(self):
        mesh = PreparedMesh(animated_shape())
        rows, ranges = mesh.rows, mesh.draw_ranges
        fixed_attributes = rows[:, [3, 4, 8, 9]].copy()
        with patch("gearwright_graphics.live_mesh._element_triangles", side_effect=AssertionError("rebuilt faces")):
            for frame in (0, 2.25, 9.5, 1, 4.1):
                mesh.set_pose("turn", frame)
        self.assertIs(rows, mesh.rows)
        self.assertIs(ranges, mesh.draw_ranges)
        np.testing.assert_array_equal(fixed_attributes, mesh.rows[:, [3, 4, 8, 9]])

    def test_draw_ranges_cover_mesh_with_independent_transparent_triangles(self):
        mesh = PreparedMesh(animated_shape())
        self.assertEqual(["wood", "metal", "glass", "glass"], [item.texture for item in mesh.draw_ranges])
        self.assertEqual([False, False, True, True], [item.transparent for item in mesh.draw_ranges])
        self.assertEqual([3, 3], [item.count for item in mesh.draw_ranges if item.transparent])
        covered = [index for item in mesh.draw_ranges for index in range(item.first, item.first + item.count)]
        self.assertEqual(list(range(len(mesh.rows))), covered)

    def test_empty_and_invalid_animation(self):
        mesh = PreparedMesh({"elements": []})
        mesh.set_pose()
        self.assertEqual((0, 10), mesh.rows.shape)
        np.testing.assert_array_equal(mesh.bounds(), np.zeros((2, 3)))
        with self.assertRaisesRegex(ValueError, "not unambiguous"):
            mesh.set_pose("missing", 1)
        shape = animated_shape()
        shape["animations"].append(shape["animations"][0])
        with self.assertRaisesRegex(ValueError, "not unambiguous"):
            PreparedMesh(shape).set_pose("turn", 1)


@unittest.skipIf(LiveModelViewport is None, "Optional PySide6 reviewer dependency is unavailable")
class ViewportPoseTests(unittest.TestCase):
    """Exercise the viewport's update contract without a window or GL driver."""

    def test_slider_bursts_apply_only_the_last_pose_at_paint(self):
        view = SimpleNamespace(base_shape={}, animation_code="", frame=0, pose_dirty=False,
                               scene_dirty=False, mesh=Mock(), update=Mock())
        for frame in (1, 2, 3.5, 5):
            LiveModelViewport.set_pose(view, "turn", frame)
        view.mesh.set_pose.assert_not_called()
        LiveModelViewport._update_pose(view)
        view.mesh.set_pose.assert_called_once_with("turn", 5)
        self.assertTrue(view.scene_dirty)
        self.assertFalse(view.pose_dirty)
        LiveModelViewport.set_pose(view, "turn", 5)
        LiveModelViewport._update_pose(view)
        view.mesh.set_pose.assert_called_once()

    def test_gpu_storage_is_allocated_once_and_reused_for_frames(self):
        view = SimpleNamespace(mesh=PreparedMesh(animated_shape()), vertex_buffer=None,
                               buffer_bytes=0, textures_dirty=True, texture_payloads={"wood": b"texture"},
                               texture_objects={}, _release_textures=Mock(), _create_texture=Mock())
        def create_buffer():
            view.vertex_buffer = Mock()
        view._create_geometry_buffer = Mock(side_effect=create_buffer)
        LiveModelViewport._upload_scene(view)
        initial_data = view.vertex_buffer.allocate.call_args.args[0]
        for frame in (1, 2, 3):
            view.mesh.set_pose("turn", frame)
            LiveModelViewport._upload_scene(view)
        view._create_geometry_buffer.assert_called_once()
        view.vertex_buffer.allocate.assert_called_once()
        self.assertEqual(3, view.vertex_buffer.write.call_count)
        self.assertNotEqual(initial_data, view.vertex_buffer.write.call_args.args[1])
        view._release_textures.assert_called_once()
        view._create_texture.assert_called_once()
        self.assertFalse(view.scene_dirty)
        # A smaller replacement shape reallocates storage, not the GL objects.
        view.mesh = PreparedMesh({"elements": animated_shape()["elements"][1:]})
        LiveModelViewport._upload_scene(view)
        self.assertEqual(2, view.vertex_buffer.allocate.call_count)
        view._create_geometry_buffer.assert_called_once()

    def test_draws_address_their_own_ranges_in_the_shared_buffer(self):
        mesh = PreparedMesh(animated_shape())
        gl, texture = Mock(), Mock()
        view = SimpleNamespace(program=Mock(), texture_objects={"missing": texture},
                               context=lambda: SimpleNamespace(functions=lambda: gl))
        for draw in mesh.draw_ranges:
            LiveModelViewport._draw_batch(view, draw, int(draw.transparent))
        calls = [entry.args[1:] for entry in gl.glDrawArrays.call_args_list]
        self.assertEqual([(draw.first, draw.count) for draw in mesh.draw_ranges], calls)

    def test_camera_redraw_keeps_geometry_and_sorts_glass_globally(self):
        shape = animated_shape()
        # Add a second transparent material at another depth so sorting cannot
        # accidentally group faces by texture or leave the load-time order.
        pane = copy.deepcopy(shape["elements"][0]["children"][0]["children"][0])
        pane.update(name="second-glass", offsetZ=32)
        pane["faces"]["north"]["texture"] = "#other-glass"
        shape["elements"].append(pane)
        mesh = PreparedMesh(shape)
        gl = Mock()
        view = SimpleNamespace(
            context=lambda: SimpleNamespace(functions=lambda: gl),
            program=Mock(), vertex_array=Mock(), mesh=mesh, scene_dirty=False,
            _update_pose=Mock(), _upload_scene=Mock(), _matrix=Mock(), _draw_batch=Mock(),
            azimuth=0, elevation=0, distance=10, target=[0, 0, 0],
        )
        LiveModelViewport.paintGL(view)
        first_order = [call.args[0] for call in view._draw_batch.call_args_list if call.args[1] == 1]
        view.azimuth = 180
        view._draw_batch.reset_mock()
        LiveModelViewport.paintGL(view)
        second_order = [call.args[0] for call in view._draw_batch.call_args_list if call.args[1] == 1]
        self.assertNotEqual(first_order[0].texture, second_order[0].texture)
        self.assertCountEqual(first_order, second_order)
        view._upload_scene.assert_not_called()
        self.assertEqual([(False,), (True,), (False,), (True,)],
                         [call.args for call in gl.glDepthMask.call_args_list])


if __name__ == "__main__":
    unittest.main()
