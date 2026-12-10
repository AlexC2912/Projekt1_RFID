import PySimpleGUI as sg
from datetime import datetime
from epc_counter import load_epc_data, locate


headings = ["ID", "EPC", "rum", "Sidst set", "Aktiviteter"]


def aktivitet(hours):
    if hours <= 0.5:
        return "Meget Høj"
    elif hours <= 1.5:
        return "Høj"
    elif hours <= 2.5:
        return "Middel"
    elif hours <= 3.5:
        return "Lav"
    else:
        return "Meget lav"

def slet_maaling(hours):
    if hours > 24:
        return True


def build_rows(epc_data):
    rows = []
    
    for ID_count, (epc_id, readers) in enumerate(epc_data.items(), start=1):
        room_name, last_seen = locate(epc_id, readers)

        time_found = datetime.fromisoformat(str(last_seen))
        hours = (datetime.now() - time_found).total_seconds() / 3600
        slet = slet_maaling(hours)
        rows.append([
            ID_count,
            epc_id,
            room_name,
            time_found.strftime("%H:%M:%S"),
            aktivitet(hours),
        ])

        #
        
        #if slet:
            #rows.remove([
                #ID_count,
                #epc_id,
                #room_name,
                #time_found.strftime("%H:%M:%S"),
                #aktivitet(hours),
            #])

    return rows


layout = [
    [sg.Push(), sg.Text("", key="-CLOCK-")],
    [
        sg.Table(
            values=build_rows(load_epc_data()),
            headings=headings,
            key="-TABLE-",
            auto_size_columns=True,
            justification="left",
            num_rows=10,
        )
    ],
]

window = sg.Window("Oversigt", layout)

while True:
    event, values = window.read(timeout=1000)

    if event == sg.WIN_CLOSED:
        break

    window["-CLOCK-"].update(datetime.now().strftime("%H:%M:%S"))
    window["-TABLE-"].update(values=build_rows(load_epc_data()))

window.close()