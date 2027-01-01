"""Compile and draw the shipped rift shader into an offscreen OpenGL target."""
import argparse
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image
from PySide6.QtGui import (QGuiApplication, QImage, QMatrix4x4, QOffscreenSurface,
                           QOpenGLContext, QSurfaceFormat, QVector2D, QVector4D)
from PySide6.QtOpenGL import (QOpenGLBuffer, QOpenGLFramebufferObject, QOpenGLShader,
                              QOpenGLShaderProgram, QOpenGLTexture, QOpenGLVertexArrayObject)
from gearwright_graphics.raster import Camera, _camera_points, _project


ROOT = Path(__file__).resolve().parents[2]
SHADERS = ROOT / "assets/gearwright/shaders"
SIZE = 256


def check(context, scene_path):
    program = QOpenGLShaderProgram()
    for kind, suffix in ((QOpenGLShader.ShaderTypeBit.Vertex, "vsh"),
                         (QOpenGLShader.ShaderTypeBit.Fragment, "fsh")):
        source = (SHADERS / f"gearwrightcontainedrift.{suffix}").read_text()
        if not program.addShaderFromSourceCode(kind, source):
            raise RuntimeError(program.log())
    if not program.link() or not program.bind():
        raise RuntimeError(program.log())
    output = QOpenGLFramebufferObject(SIZE, SIZE)
    if not output.bind():
        raise RuntimeError("Could not bind the offscreen color target")
    vao = QOpenGLVertexArrayObject()
    vao.create()
    vao.bind()
    quad = QOpenGLBuffer(QOpenGLBuffer.Type.VertexBuffer)
    quad.create()
    quad.bind()
    corners = np.array([[-1,-1,0],[1,-1,0],[1,1,0],[-1,1,0]], np.float32)
    quad.allocate(corners.tobytes(), corners.nbytes)
    program.enableAttributeArray(0)
    program.setAttributeBuffer(0, 0x1406, 0, 3, 12)  # GL_FLOAT
    gl = context.functions()
    gl.glViewport(0, 0, SIZE, SIZE)
    gl.glClearColor(0, 0, 0, 0)
    gl.glEnable(0x0BE2)  # GL_BLEND, premultiplied destination for Qt image readback
    gl.glBlendFuncSeparate(0x0302, 0x0303, 1, 0x0303)
    program.setUniformValue("projectionMatrix", QMatrix4x4())
    program.setUniformValue("invFrameSize", QVector2D(1/SIZE, 1/SIZE))
    gl.glUniform1i(program.uniformLocation("primaryFb"), 0)
    gl.glUniform1i(program.uniformLocation("depthTex"), 1)

    def draw(clock=0.0, brightness=190, foreground=False, scene=True, radius=1.0, shop=None, creative=False, tiles=False):
        program.bind()
        projection = QMatrix4x4()
        if shop is not None:
            projection.setColumn(0, QVector4D(*axes[0],0,0))
            projection.setColumn(1, QVector4D(*axes[1],0,0))
            projection.setColumn(3, QVector4D(*center_ndc,0,1))
        projection.scale(radius)
        program.setUniformValue("modelViewMatrix", projection)
        gl.glUniform1f(program.uniformLocation("counter"), clock)
        gl.glUniform1i(program.uniformLocation("hasScene"), int(scene))
        gl.glUniform1i(program.uniformLocation("creative"), int(creative))
        textures = []
        for index, value in enumerate((brightness, 0 if foreground else 255)):
            image = QImage(SIZE, SIZE, QImage.Format.Format_RGBA8888)
            image.fill(0xff000000 | value*0x010101)
            if tiles and index == 0:
                pixels = np.frombuffer(image.bits(),dtype=np.uint8).reshape(SIZE,SIZE,4)
                y,x = np.indices((SIZE,SIZE))
                pixels[:,:,:3] = (32 + 160*((x//16 + y//16)%2))[...,None]
            textures.append(QOpenGLTexture(shop if shop is not None and index == 0 else image))
        for index, texture in enumerate(textures):
            texture.bind(index)
        output.bind()
        vao.bind()
        gl.glClear(0x4000)  # GL_COLOR_BUFFER_BIT
        gl.glDrawArrays(0x0006, 0, 4)  # GL_TRIANGLE_FAN
        result = output.toImage().convertToFormat(QImage.Format.Format_RGBA8888)
        return np.frombuffer(result.constBits(), dtype=np.uint8).reshape(result.height(),result.width(),4).copy()

    full, later = draw(), draw(clock=1.5)
    black, blocked = draw(brightness=0), draw(foreground=True)
    fallback, half = draw(scene=False), draw(radius=.5)
    center = (SIZE//2, SIZE//2)
    assert full[center][3] == 255 and full[0,0,3] == 0
    assert full[center][0] > full[center][1] > full[center][2]
    assert 0 < black[center][0] < full[center][0]
    pink = draw(creative=True)
    assert pink[center][0] > pink[center][2] > 2*int(pink[center][1])
    tiles = draw(tiles=True)
    warped = draw(tiles=True, clock=1.5)
    core = np.s_[100:156,100:156]
    # The silhouettes and grid move even well inside the ragged outline.
    assert np.mean((tiles[core][...,0]>130) != (warped[core][...,0]>130)) > .2
    assert np.array_equal(tiles[...,3],full[...,3])
    assert draw(clock=3.6)[core][...,0].min() > 130
    assert not draw(clock=3.6, foreground=True, creative=True)[...,3].any()
    assert np.count_nonzero((black[...,0]>120) & (black[...,3]>75)) > 250, "No luminous rim on the dark opening"
    assert not blocked[...,3].any() and fallback[center][3] == 255
    change = np.count_nonzero(full[...,3] != later[...,3]) / (SIZE*SIZE)
    assert change > .1, f"Only {change:.2%} of the pixels changed opacity"
    assert .23 < half[...,3].sum()/full[...,3].sum() < .27
    folder = ROOT/"generated/photoshoot/whole-workshop"
    folder.mkdir(parents=True, exist_ok=True)
    Image.fromarray(np.hstack((half, tiles, warped, pink, black, blocked, fallback))).save(folder/"shader.png")
    print("Rift shader compiled, linked and drew. Growth, motion, scene distortion, creative tint, darkness, occlusion and fallback passed.")
    if scene_path is None:
        return
    # Project the ring plane into the CPU photoshoot. Supply the actual wall
    # as a color texture with far depth. Foreground occlusion is tested above.
    with Image.open(scene_path/"isometric.png") as original:
        shop = original.convert("RGBA")
    w, h = shop.size
    flipped = shop.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes()
    source = QImage(flipped, w, h, QImage.Format.Format_RGBA8888)
    manifest = json.loads((scene_path/"manifest.json").read_text())
    view = manifest["camera"][0]
    is_creative = manifest["textures"].get("copper") == "gearwright:block/creative-enamel"
    camera = Camera(view["position"], view["target"], w, h, orthographic=True,
                    orthographic_scale=view["orthographicScale"])
    origin = np.array([18.25,18.25,6.35])/16
    points = np.array([origin, origin+[.555,0,0], origin+[0,.555,0]])
    pixels, _ = _project(_camera_points(points,camera),camera)
    ndc = pixels*[2/w,-2/h]+[-1,1]
    center_ndc, axes = ndc[0], ndc[1:]-ndc[0]
    output = QOpenGLFramebufferObject(w,h)
    gl.glViewport(0,0,w,h)
    program.bind()
    program.setUniformValue("invFrameSize", QVector2D(1/w, 1/h))
    frames = []
    for i in range(60):
        size = 1 if is_creative else math.sqrt(min(1,i/15,(59-i)/14))
        overlay = draw(clock=i*math.tau/60, radius=size, shop=source, creative=is_creative)
        frames.append(Image.alpha_composite(shop,Image.fromarray(overlay)).convert("RGB"))
    name = "creative-effect" if is_creative else "installed-effect"
    frames[32].save(folder/(name+".png"))
    frames[0].save(folder/(name+".gif"),save_all=True,append_images=frames[1:],duration=90,loop=0)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scene",type=Path,help="A fixed-render-shop photoshoot for a live shader preview")
    args = parser.parse_args()
    app = QGuiApplication([])
    fmt = QSurfaceFormat()
    fmt.setVersion(3, 3)
    fmt.setProfile(QSurfaceFormat.OpenGLContextProfile.CoreProfile)
    surface = QOffscreenSurface()
    surface.setFormat(fmt)
    surface.create()
    context = QOpenGLContext()
    context.setFormat(fmt)
    if not context.create() or not context.makeCurrent(surface):
        raise RuntimeError("Offscreen OpenGL 3.3 context unavailable")
    try:
        check(context, args.scene)
    finally:
        context.doneCurrent()
