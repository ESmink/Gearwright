"""Prepared cuboid mesh: fixed materials/UVs, bulk animation transforms.

No Qt or GPU context is needed, so the live pose path can be compared directly
with the diagnostic renderer and benchmarked without opening a window.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Mapping

import numpy as np

from .animation import evaluate_animation
from .geometry import _element_triangles, _matrix, _texture_dimensions


@dataclass(frozen=True)
class DrawRange:
    texture: str
    transparent: bool
    first: int
    count: int


@dataclass(frozen=True)
class _Node:
    element: Mapping[str, Any]
    name: str
    parent: int
    parent_origin: np.ndarray
    local: np.ndarray


class PreparedMesh:
    """Compile topology once and keep one interleaved vertex array per shape."""

    def __init__(self, shape: Mapping[str, Any]) -> None:
        self.animations = shape.get("animations") or shape.get("Animations") or []
        self.nodes: list[_Node] = []
        local_triangles = []
        triangle_nodes = []
        width, height, sizes = _texture_dimensions(shape)

        def visit(elements, parent: int, parent_origin: np.ndarray) -> None:
            for element in elements:
                index = len(self.nodes)
                local = _matrix(element)
                local[:3, 3] += parent_origin
                self.nodes.append(_Node(
                    element, str(element.get("name", element.get("Name", ""))),
                    parent, parent_origin, local,
                ))
                faces = _element_triangles(element, np.eye(4), width, height, sizes)
                local_triangles.extend(faces)
                triangle_nodes.extend([index] * len(faces))
                origin = np.asarray(element.get("from", element.get("From", (0, 0, 0))), dtype=float) / 16
                visit(element.get("children", element.get("Children", [])) or [], index, origin)

        visit(shape.get("elements", shape.get("Elements", [])) or [], -1, np.zeros(3))
        # Opaque materials share draws. Transparent triangles keep independent
        # ranges in the SAME buffer for global back-to-front sorting at draw time.
        opaque: dict[str, list[int]] = {}
        transparent = []
        for index, triangle in enumerate(local_triangles):
            if triangle.alpha_mode == "transparent":
                transparent.append(index)
            else:
                opaque.setdefault(triangle.texture, []).append(index)
        order = []
        self.draw_ranges: list[DrawRange] = []
        for texture, indices in opaque.items():
            self.draw_ranges.append(DrawRange(texture, False, len(order) * 3, len(indices) * 3))
            order.extend(indices)
        for index in transparent:
            self.draw_ranges.append(DrawRange(local_triangles[index].texture, True, len(order) * 3, 3))
            order.append(index)
        self.triangle_order = np.asarray(order, dtype=np.intp)
        ordered = [local_triangles[index] for index in order]
        self.triangle_nodes = np.asarray(triangle_nodes, dtype=np.intp)[self.triangle_order]
        self.local_vertices = np.asarray([item.vertices for item in ordered], dtype=float).reshape(-1, 3, 3)
        self.rows = np.zeros((len(ordered) * 3, 10), dtype=np.float32)
        self._faces = self.rows.reshape(-1, 3, 10)
        if ordered:
            self._faces[:, :, 3:5] = np.asarray([item.uvs for item in ordered])
            self._faces[:, :, 8] = np.asarray([item.glow / 255 for item in ordered])[:, None]
            self._faces[:, :, 9] = np.asarray([item.opacity for item in ordered])[:, None]
        # The last matrix is the identity parent of all roots (parent == -1).
        self.transforms = np.repeat(np.eye(4)[None, :, :], len(self.nodes) + 1, axis=0)
        self.centers = np.zeros((len(ordered), 3))
        self.set_pose()

    def set_pose(self, animation: str = "", frame: float = 0.0) -> None:
        pose = {}
        if animation:
            matches = [item for item in self.animations if item.get("code", item.get("Code")) == animation]
            if len(matches) != 1:
                raise ValueError(f"animation code '{animation}' is not unambiguous")
            pose = evaluate_animation(matches[0], frame, mode="loop")
        for index, node in enumerate(self.nodes):
            values = pose.get(node.name)
            local = node.local
            if values:
                local = _matrix({**node.element, **values})
                local[:3, 3] += node.parent_origin
            self.transforms[index] = self.transforms[node.parent] @ local
        matrices = self.transforms[self.triangle_nodes]
        points = self.local_vertices @ matrices[:, :3, :3].transpose(0, 2, 1)
        points += matrices[:, None, :3, 3]
        normals = np.cross(points[:, 1] - points[:, 0], points[:, 2] - points[:, 0])
        lengths = np.linalg.norm(normals, axis=1, keepdims=True)
        np.divide(normals, lengths, out=normals, where=lengths != 0)
        self._faces[:, :, :3] = points
        self._faces[:, :, 5:8] = normals[:, None, :]
        self.centers[:] = points.mean(axis=1)

    def bounds(self) -> tuple[np.ndarray, np.ndarray]:
        if not len(self.rows):
            return np.zeros(3), np.zeros(3)
        return self.rows[:, :3].min(axis=0), self.rows[:, :3].max(axis=0)
