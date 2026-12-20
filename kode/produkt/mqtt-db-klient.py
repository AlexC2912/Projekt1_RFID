import sqlite3
import json
import paho.mqtt.client as mqtt






class Database:
    def __init__(self, filename="sensor_data.db"):
        """
        Opretter (eller forbinder til, hvis database filen findes) en database.
        Laver en tabel, der hedder measurements med 4 kolloner, ID, reader, epc, timestamp.

        ID: Unik tæller for logning
        Reader: Readeren, der læste tagget
        EPC: EPC der blev læst
        timestamp: tidsstempling, der bliver påført af SQLite.

        Paramtre:
        filename -- Database navnet (Standard "sensor_data.db") 
        
        """

        self.conn = sqlite3.connect(filename)
        self.cur = self.conn.cursor()

        self.cur.execute("""
        CREATE TABLE IF NOT EXISTS measurements (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            reader TEXT,
            epc TEXT,
            timestamp DATETIME DEFAULT CURRENT_TIMESTAMP
        )
        """)

        self.conn.commit()

    def insert_measurement(self, reader, epc):
        '''
        Indsætter data med reader og epc i databasen

        Parametre:
        Reader: Readeren, der læste tagget
        EPC: EPC der blev læst
        
        '''
        self.cur.execute(
            """
            INSERT INTO measurements(reader, epc)
            VALUES (?, ?)
            """,
            (reader, epc)
        )
        self.conn.commit()

    def close(self):
        self.conn.close()


db = Database()


def on_message(client, userdata, msg):
    '''
    Beskriver hvad MQTT klienten skal gøre ved beskeden, når den får den af brokeren.
    Standard parametre til funktionen, der bliver beskrevet på paho.mqqt.python github. 
    https://github.com/eclipse-paho/paho.mqtt.python/tree/master og udviklernes hjemmeside:
    https://eclipse.dev/paho/files/paho.mqtt.python/html/client.html
    
    Beskeden over MQTT bliver lavet om fra bytes og indlæst som json og indsætter de to værdier ind i databasen.

    Parametre:
    client -- Hvilken MQTT Klient der modtog beskeden
    userdata -- Hvis der var bruger defineret data tilknyttet den mqtt klient objekt, der modtog
    msg -- Den egentlige besked, der er blevet modtaget
    '''

    payload = msg.payload.decode()
    data = json.loads(payload)
    db.insert_measurement(data["reader"], data["epc"]) 

    print(f"Gemt: reader={data["reader"]}, epc={data["epc"]}") #Kan kommenteres væk for at fjerne debug besked.



'''
Opretter klient objekt, der forbindes til MQTT-brokeren, får at vide den skal bruge 
on_message funktionen til at behandle data og "subscriber" til test tema.
'''

client = mqtt.Client() 
client.on_message = on_message

try:
    client.connect("localhost", 1883)
    client.subscribe("test")

    client.loop_forever()

finally:
    db.close()
    client.disconnect()
