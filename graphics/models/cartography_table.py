"""Approved waypoint-stamping arm with three direct temporal drives."""
from gearwright_graphics.model import ModelPackage
from graphics.models.parts.cartography_table import METADATA, SURFACE, runtime_shapes


def build() -> ModelPackage:
    package = ModelPackage('cartography_table')
    for kind, shape in runtime_shapes().items():
        package.shape(shape, f'assets/gearwright/shapes/block/cartography-table-{kind}.json')
    return package
