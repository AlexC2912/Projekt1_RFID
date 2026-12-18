import colorsys
import math
import PySimpleGUI as sg
from pathlib import Path
from io import BytesIO
from PIL import Image, ImageDraw, ImageFont
from epc_counter import load_epc_data, locate, reset
import GUI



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
    """
    Denne funktion gør at hver tag der læses repræsenteres af en unik farve.
    Den sikrer sig desuden at farven ikke er den samme for to målinger, ved at tjekke om farven allerede er i ID_colors.
    Farven af cirklen afhænger af hvor mange målinger der i forvejen er, og her ganges længden af ID_Colors med 0.618033988749895, som er det gyldne snit, og sikrer at farverne ikke ligner hinanden.
    
    Parameter:
    epc_id: ID'et for det EPC der læses.

    Returnerer:
    Funktionen returnerer den farve der er er udregnet ud fra epc_id'et.

    """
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

def draw_room_dots(draw, image_size, room, people):
    """
    Tegner cirklerne på kortet, der hver repræsenterer et tag der læses af en reader.
    Funktionen tager draw, image size, room og people som input.
    Draw bruges til at tegne cirklerne, image size til at beregne størrelsen af kortet, for at kunne tegne cirkler i de korrekte positioner, room til at vælge hvilket rum der skal tegnes i, og people til at bestemme hvor mange cirkler der skal tegnes.
    
    Parameter:
        draw: Tegner selve cirklerne på mappen.
        Image_size: Størrelsen af billedet, som bruges til at beregne hvor en cirkel skal tegnes.
        room: Hvilket rum, draw skal tegne i
        people: Listen af de tags som er blevet læst af readers, og som skal tegnes.

    Resultat:
    Funktionen tegner cirklerne på kortet, samt et nummer ovenpå som er deres ID nummer.

    """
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
    """
    create_map_image opretter et billede af kortet med cirkler, der viser de forskellige tags der er blevet læst af readers.
    Funktionen henter epc_data fra load_epc_data, og sorterer dem i grupper baseret på hvilket rum de er i.
    Billedet bliver gemt som bytes i PNG-format og returneret som output, for at undgå at gemme det som en fil ved hver opdatering.
    
    Parameter:
    NULL
    
    Returnerer:
    Funktionen returnerer billedet som bytes i PNG-format.

    """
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
    [sg.Push(), sg.Button("Luk"), sg.Push(), sg.Button("Reset målinger"), sg.Button("Åben Liste")],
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

    if event == "Reset målinger":
        Reset = True
        reset(Reset)
    
    if event == "Åben Liste":
        GUI.main()
    
    window["-MAP-"].update(data=create_map_image())

window.close()