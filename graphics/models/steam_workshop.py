"""Runtime pieces of the approved B kettle, radiator, hotplate and oscillating engine."""

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage
from graphics.models.parts import modular_steam_engine as modular
from graphics.models.parts.boiler_service import fitting, hearth, pointer, shell, wall
from graphics.models.parts.steam_consumers import brick_stove, grille, stove_body, stove_fitting
from graphics.models.parts.steam_workshop import (
    FINISHES, engine, new_model, outside_faces,
)


def build():
    package = ModelPackage("steam_workshop")

    def emit(name, shape):
        package.shape(shape, f"assets/gearwright/shapes/block/steam/{name}.json")

    for finish in FINISHES:
        for size in (1, 2):
            for height in (1, 2):
                name = f"kettle-{finish}-{size}-{height}"
                root = new_model(name)
                shell(root.joint("vessel", (0,-16,0)), size, size, height, finish)
                emit(name, root.shape)
    for mode in ("water", "steam"):
        root = new_model("fitting-"+mode)
        fitting(root, mode)
        emit(root.shape.id, root.shape)
    root = new_model("gauge-pointer")
    pointer(root)
    emit(root.shape.id,root.shape)
    root = new_model("equalizer")
    for y in (5, 11):
        root.sleeve(f"connection-{y}", (8,y,0), "z", 1, 2.2, "copper", thickness=.35)
    emit(root.shape.id, root.shape)
    for piece in ("bed","loaded","cold","door","door-open","feed","wall","inventory","top-feed"):
        name = "hearth-"+piece
        root = new_model(name)
        root.shape.texture("coal","game:block/coal/bituminous")
        if piece in ("bed","loaded","cold","inventory"):
            hearth(root, {"bed":"lit","loaded":"loaded"}.get(piece,"empty"))
            if piece == "inventory":
                for direction,_,face in outside_faces(root,1,1):
                    wall(face,"door" if direction=="north" else "wall")
        elif piece=="top-feed":
            root.rim("feed-collar",8,8,16,16.55,3.8,.55,"iron")
        else:
            wall(root,"door" if piece.startswith("door") else piece,piece=="door-open")
        emit(name, root.shape)
    emit("radiator", grille())
    emit("hotplate", brick_stove())
    emit("hotplate-body", stove_body().shape)
    for piece, connected in (("hotplate-plug",False), ("hotplate-socket",True)):
        root = new_model(piece)
        stove_fitting(root, connected)
        emit(piece, root.shape)
    emit("engine", engine("single-cylinder"))
    emit("engine-inline", engine("inline-cylinder", end_wheel=False))
    emit("shaft-bare", modular.assemble("shaft-bare", (None,), component="shaft"))
    for stroke,radius in modular.STROKES.items():
        name = "shaft-"+stroke
        emit(name, modular.assemble(name,(modular.Cylinder(radius),),component="shaft"))
        for bore,width in modular.BORES.items():
            for finish in modular.FINISHES:
                name = f"cylinder-{stroke}-{bore}-{finish}"
                emit(name, modular.assemble(name,(modular.Cylinder(radius,width,finish),),component="cylinder"))
    emit("engine-receiver", modular.assemble("engine-receiver", (), component="receiver"))
    return finish_workshop(package)
