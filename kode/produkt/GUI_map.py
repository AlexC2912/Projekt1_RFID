import colorsys
import math
import PySimpleGUI as sg
from pathlib import Path
from io import BytesIO
from PIL import Image, ImageDraw, ImageFont
from epc_counter import load_epc_data, locate
import subprocess
import sys



image_path = Path(__file__).parent / "Designer.png"
screen_width, screen_height = sg.Window.get_screen_size()

ROOM_AREAS = {
    "grupperum": (0.30, 0.35, 0.56, 0.38),
    "toilet": (0.74, 0.28, 0.91, 0.34),
    "ude": (0.63, 0.80, 0.91, 0.96),
}

#Definerer listen af hvilket farver der bruges i programmet
ID_COLORS = {}

#Funktion der sikrer sig at hver ID har en unik farve uanset hvor mange 
#ID'ere der er
def color_for_epc(epc_id):
    if epc_id not in ID_COLORS:
        hue = (len(ID_COLORS) * 0.618033988749895) % 1

        while True:
            color = tuple(
                round(channel * 255)
                for channel in colorsys.hsv_to_rgb(hue, 0.8, 0.9)
            )
            if color not in ID_COLORS.values():
                ID_COLORS[epc_id] = color
                break
            hue = (hue + 0.01) % 1

    return ID_COLORS[epc_id]

#Her defineres funktionen for at tegne selve ID'erene ind i kortet, og skrive deres ID på toppen af deres cirkler
def draw_room_dots(draw, image_size, room, people):
    if not people:
        return

    width, height = image_size
    left, top, right, bottom = ROOM_AREAS[room]

    x_start = int(left * width)
    y_start = int(top * height)
    area_width = int((right - left) * width)
    area_height = int((bottom - top) * height)

    count = len(people)
    columns = max(1, math.ceil(math.sqrt(count * area_width / area_height)))
    rows = math.ceil(count / columns)

    radius = max(
        50,
        min(12, area_width // (columns * 3), area_height // (rows * 3)),
    )
    font = ImageFont.load_default(size=48)

    for index, (id_number, epc_id) in enumerate(people):
        column = index % columns
        row = index // columns

        x = x_start + int((column + 0.5) * area_width / columns)
        y = y_start + int((row + 0.5) * area_height / rows)
        color = ID_COLORS[epc_id]

        draw.ellipse(
            (x - radius, y - radius, x + radius, y + radius),
            fill=color,
            outline="white",
            width=2,
        )

        #ID nummeret omdannes så det eventuelt kan tegnes oven på cirklen
        label = str(id_number)
        
        text_box = draw.textbbox((0, 0), label, font=font)
        text_width = text_box[2] - text_box[0]
        text_height = text_box[3] - text_box[1]

        draw.text(
            (x - text_width // 2, y - radius - text_height - 3),
            label,
            fill=color,
            font=font,
            stroke_width=2,
            stroke_fill="white",
        )


def create_map_image():
    epc_data = load_epc_data()
    people_by_room = {
        "grupperum": [],
        "toilet": [],
        "ude": [],
    }

    for id_number, (epc_id, readers) in enumerate(
        sorted(epc_data.items()),
        start=1,
    ):
        color_for_epc(epc_id)
        room, _ = locate(epc_id, readers)

        if room in people_by_room:
            people_by_room[room].append((id_number, epc_id))

    with Image.open(image_path) as source:
        map_image = source.convert("RGB")

    draw = ImageDraw.Draw(map_image)

    for room, people in people_by_room.items():
        draw_room_dots(draw, map_image.size, room, people)

    map_image.thumbnail((
        int(screen_width * 0.9),
        int(screen_height * 0.65),
    ))

    image_buffer = BytesIO()
    map_image.save(image_buffer, format="PNG")
    return image_buffer.getvalue()


layout = [
    [sg.Push(), sg.Image(data=create_map_image(), key="-MAP-"), sg.Push()],
    [sg.Push(), sg.Button("Luk"), sg.Push(), sg.Button("Åben Liste")],
]

window = sg.Window(
    "Kort",
    layout,
    location=(None, None),
    resizable=True,
)

while True:
    event, values = window.read(timeout=1000)

    if event == sg.WIN_CLOSED or event == "Luk":
        break

    if event == "Åben Liste":
        script_path = Path(__file__).with_name("GUI.py")
        subprocess.Popen([sys.executable, str(script_path)])
    
    window["-MAP-"].update(data=create_map_image())

window.close()