"""Review entry points for the approved Worldspike definition."""
from graphics.models.parts.worldspike import (
    ANIMATION_CODE, DESIGN_NOTES, FPS, FRAME_COUNT, REVIEW_FRAMES,
    clearance_audit, mechanism_audit, skeleton_shape, temporal_shape,
)

if __name__ == '__main__':
    from runpy import run_module
    run_module('graphics.models.parts.worldspike', run_name='__main__')
