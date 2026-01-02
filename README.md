# MTP Simulator – OPC UA Based PEA Simulation Server

## 📌 Overview
The **MTP Simulator** is a Windows-based **OPC UA Simulation Server** developed to
simulate **third-party Process Equipment Assemblies (PEA)** using **MTP/AML files**.
The project enables early validation of **Honeywell Distributed Control System (DCS)**
integration without requiring access to physical equipment.

By dynamically translating MTP/AML definitions into an OPC UA address space,
the simulator allows systems such as **POL** and tools like **UaExpert** to perform
standard **read/write operations**, closely emulating real industrial equipment behavior.

---

## 🎯 Problem Statement
Integration of third-party equipment into Honeywell DCS requires **MTP Builder**
configurations and access to the **actual physical equipment (PEA)**.
However, physical hardware is:
- Costly
- Not always available during early development
- A major cause of integration delays

---

## 💡 Solution
This project addresses the problem by providing a **software-only simulation**
of PEA behavior:
- Consumes **MTP/AML files**
- Extracts OPC UA item definitions
- Dynamically generates an OPC UA server
- Enables secure client communication without physical hardware

---

## ⚙️ Key Features
- Windows-based OPC UA Simulation Server
- AML → OPC UA node translation
- Dynamic OPC UA address space creation
- Read / Write operations via OPC UA clients
- POL connectivity using Endpoint URL
- SQL-based persistence of node data
- PKI-based authentication and encrypted communication
- Access control and audit logging
- Safe defaults and failover handling

---

## 🧠 Conceptual Workflow
1. Load MTP / AML file
2. Parse AML definitions
3. Generate OPC UA nodes dynamically
4. Start OPC UA Simulation Server
5. Connect using POL or UaExpert
6. Perform read/write operations on simulated values

---

## 🛠️ Technology Stack
- **Language:** C# (.NET)
- **Protocol:** OPC UA
- **Standards:** MTP, AML
- **Database:** SQLite
- **Security:** PKI, certificate-based authentication
- **Platform:** Windows
- **Client Tools:** UaExpert, Honeywell POL

---

## 🚀 How to Run (Demo)
1. Clone or download this repository
2. Open the solution file (`.sln`) in Visual Studio
3. Build and run the project
4. Load an MTP/AML file when prompted
5. Start the OPC UA Server
6. Connect using UaExpert via the provided Endpoint URL
7. Browse nodes and perform read/write operations

---

## 📊 Outcomes Achieved
- Successful simulation of OPC UA items defined in MTP files
- Verified communication with OPC UA clients
- Demonstrated read/write capability without physical equipment
- Early-stage validation of DCS integration workflows

---

## 🎓 Academic & Industry Context
- Developed as part of an **industry-aligned academic project**
- Supported by **Honeywell**
- Demonstrates real-world application of industrial communication standards
- Suitable for MTP evaluation, viva, and technical demonstrations

---

## ⚠️ Notes
- Runtime-generated files (certificates, databases, binaries) are excluded
- This repository focuses on source code and documentation
- Sample AML files may be sanitized for demonstration purposes

---

## 📄 Disclaimer
This project is intended for **educational, research, and demonstration purposes only**.
It does not represent a production-ready industrial control system.

---

## 👥 Team
**Team Name:** Code Warriors  
**Institution:** Manipal Institute of Technology, Bengaluru  

**Members:**
- Disha R Rao  
- Rishabh Singh  
- Arun Kumar Sahu  
- Yash Swastik  

---

## ⭐ Acknowledgements
- Honeywell
- OPC Foundation
- Manipal Institute of Technology, Bengaluru
