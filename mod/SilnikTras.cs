// Szybsze liczenie tras TM:PE – ten sam algorytm i ten sam wynik, mniej pracy procesora.
// Na podstawie CustomPathFind z Traffic Manager: President Edition (licencja MIT, © CSLMods TM:PE Team).
// Różnice względem oryginału (bez wpływu na wynik): element kolejki przez referencję zamiast kopii, koszt i cel pasa
// w jednej tablicy, odrzucanie pasów z tańszym dojściem PRZED liczeniem odległości, pamiętana pozycja i losowość pasa,
// prosty odczyt ograniczeń prędkości.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using ColossalFramework.Math;
using HarmonyLib;
using TrafficManager.API.Manager;
using TrafficManager.API.Traffic.Data;
using TrafficManager.API.Traffic.Enums;
using TrafficManager.Custom.PathFinding;
using TrafficManager.Manager.Impl;
using TrafficManager.State;
using TrafficManager.TrafficLight.Impl;
using TrafficManager.Util;
using UnityEngine;

namespace Watki
{
internal sealed class SilnikTras
{
	private struct BufferItem
	{
		public PathUnit.Position Position;
		public float ComparisonValue;
		public float MethodDistance;
		public float Duration;
		public uint LaneId;
		public NetInfo.Direction Direction;
		public NetInfo.LaneType LanesUsed;
		public VehicleInfo.VehicleType VehiclesUsed;
		public float TrafficRand;
	}
	private struct Loc { public uint znak; public float koszt; public PathUnit.Position cel; }

	private const int BRAK = int.MinValue;
	private readonly RoutingManager routingManager = RoutingManager.Instance;
	private readonly JunctionRestrictionsManager junctionManager = JunctionRestrictionsManager.Instance;
	private readonly VehicleRestrictionsManager vehicleRestrictionsManager = VehicleRestrictionsManager.Instance;
	private readonly CustomSegmentLightsManager customTrafficLightsManager = CustomSegmentLightsManager.Instance;
	private readonly TrafficMeasurementManager trafficMeasurementManager = TrafficMeasurementManager.Instance;
	private LaneEndRoutingData[] laneRoutings_;
	private SegmentRoutingData[] segRoutings_;
	private SegmentDirTrafficData[] ruch_;
	private float[] predkosci_;
	private NetInfo[] infos_ = new NetInfo[0];
	private VehicleInfo.VehicleCategory vehicleCategory_;
	private NetSegment[] segmentBuffer_;
	private NetNode[] nodeBuffer_;
	private NetLane[] laneBuffer_;
	private GlobalConfig globalConf_;
	private SavedGameOptions savedGameOptions_;
	private Array32<PathUnit> pathUnits_;
	private object bufferLock_;
	private int bufferMinPos_, bufferMaxPos_;
	private Loc[] loc_;
	private readonly BufferItem[] buffer_ = new BufferItem[65536];
	private readonly int[] bufferMin_ = new int[1024], bufferMax_ = new int[1024];
	private float maxLength_;
	private uint startLaneA_, startLaneB_, endLaneA_, endLaneB_, vehicleLane_;
	private byte startOffsetA_, startOffsetB_, vehicleOffset_;
	private NetSegment.Flags carBanMask_, disableMask_;
	private bool ignoreBlocked_, stablePath_, randomParking_, transportVehicle_, ignoreCost_;
	private Randomizer pathRandomizer_;
	private uint pathFindIndex_, znacznik_;
	private NetInfo.LaneType laneTypes_;
	private VehicleInfo.VehicleType vehicleTypes_;
	private PathUnitQueueItem queueItem_;
	private ExtVehicleType allowedPathVehicleTypes_;
	private bool isHeavyVehicle_, isRoadVehicle_, isLaneArrowObeyingEntity_, customSpeed_;
	private ushort startSegmentA_, startSegmentB_;
	private LaneEndTransitionGroup grupa_;
	private bool posOk_, losOk_; private byte posOff_; private Vector3 pos_; private int los_;
	private BufferItem wynik_, koniecA_, koniecB_; private byte wynikB_;
	internal long StatKrokow;

	private readonly FieldInfo polePredkosci_;
	internal SilnikTras(FieldInfo polePredkosci)
	{
		polePredkosci_ = polePredkosci;
	}

	// Tablice odczytywane przy każdej trasie: Limit Changer powiększa je dopiero przy wczytaniu miasta.
	private void Odswiez()
	{
		predkosci_ = (float[])polePredkosci_.GetValue(SpeedLimitManager.Instance);
		laneRoutings_ = routingManager.LaneEndBackwardRoutings;
		segRoutings_ = routingManager.SegmentRoutings;
		ruch_ = trafficMeasurementManager.SegmentDirTrafficData;
		pathUnits_ = Singleton<PathManager>.instance.m_pathUnits;
		bufferLock_ = Singleton<PathManager>.instance.m_bufferLock;
		int pasow = Singleton<NetManager>.instance.m_lanes.m_buffer.Length;
		if (loc_ == null || loc_.Length != pasow) loc_ = new Loc[pasow];
		int n = PrefabCollection<NetInfo>.PrefabCount();
		if (infos_.Length == n) return;
		var t = new NetInfo[n];
		for (int i = 0; i < n; i++) t[i] = PrefabCollection<NetInfo>.GetPrefab((uint)i);
		infos_ = t;
	}

	// Zamiast CustomPathFind.PathFindImplementation.
	internal void Licz(uint unit, ref PathUnit data, PathUnitQueueItem q, uint indeks)
	{
		Odswiez();
		queueItem_ = q; pathFindIndex_ = indeks; znacznik_ = licznikZnaku = (licznikZnaku + 1) & 0x7FFF;
		if (Szukaj(unit, ref data)) Zapisz(unit);
		else pathUnits_.m_buffer[unit].m_pathFindFlags |= PathUnit.FLAG_FAILED;
	}

	// Próba: to samo szukanie bez zapisu; pozycje trasy do listy. -1 = brak trasy.
	private uint licznikZnaku;   // własny, żeby żadne dwa szukania nie miały tego samego znacznika
	internal bool Proba(uint unit, ref PathUnit data, PathUnitQueueItem q, uint indeks, List<PathUnit.Position> trasa, out float dlugosc)
	{
		Odswiez();
		queueItem_ = q; pathFindIndex_ = indeks; znacznik_ = licznikZnaku = (licznikZnaku + 1) & 0x7FFF;
		dlugosc = 0f; trasa.Clear();
		if (!Szukaj(unit, ref data)) return false;
		dlugosc = (laneTypes_ != NetInfo.LaneType.Pedestrian && (laneTypes_ & NetInfo.LaneType.Pedestrian) != 0) ? wynik_.Duration : wynik_.MethodDistance;
		PathUnit.Position p = wynik_.Position;
		if (!Te(p, koniecA_.Position) && !Te(p, koniecB_.Position))
		{
			if (wynikB_ != p.m_offset) { var p2 = p; p2.m_offset = wynikB_; trasa.Add(p2); }
			trasa.Add(p);
			p = loc_[wynik_.LaneId].cel;
		}
		for (int k = 0; k < 100000; k++)
		{
			trasa.Add(p);
			if (Te(p, koniecA_.Position) || Te(p, koniecB_.Position)) return true;
			p = loc_[PathManager.GetLaneID(p)].cel;
		}
		return false;
	}
	internal static bool Te(PathUnit.Position a, PathUnit.Position b) { return a.m_segment == b.m_segment && a.m_lane == b.m_lane && a.m_offset == b.m_offset; }

	private float Predkosc(uint laneId, NetInfo.Lane lane)
	{
		if (!customSpeed_ || lane.m_finalDirection == NetInfo.Direction.None
			|| (lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) == 0
			|| (lane.m_vehicleType & (VehicleInfo.VehicleType.Car | VehicleInfo.VehicleType.Metro | VehicleInfo.VehicleType.Train | VehicleInfo.VehicleType.Tram | VehicleInfo.VehicleType.Monorail | VehicleInfo.VehicleType.Trolleybus)) == 0)
			return lane.m_speedLimit;
		return predkosci_[laneId];
	}

	private static VehicleInfo.VehicleCategory Kat(NetInfo.Lane l)
	{
		return VehicleInfo.GetCategory(l.m_vehicleCategoryPart1, l.m_vehicleCategoryPart2);
	}

	private static bool Typ(NetInfo.Lane l, NetInfo.LaneType lt, VehicleInfo.VehicleType vt, VehicleInfo.VehicleCategory vc)
	{
		var t = l.m_laneType;
		if (lt != NetInfo.LaneType.None && (lt & t) == 0) return false;
		if ((t & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.Parking | NetInfo.LaneType.CargoVehicle | NetInfo.LaneType.TransportVehicle)) == 0)
		{
			if (t == NetInfo.LaneType.Pedestrian) return true;
		}
		else if (vt != VehicleInfo.VehicleType.None && (vt & l.m_vehicleType) == 0) return false;
		return vc == VehicleInfo.VehicleCategory.None || (VehicleInfo.GetCategory(l.m_vehicleCategoryPart1, l.m_vehicleCategoryPart2) & vc) != 0;
	}

	private static float Odl(Vector3 a, Vector3 b)
	{
		float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
		return (float)Math.Sqrt((float)(x * x + y * y + z * z));
	}

	// Pozycja na pasie zdejmowanego elementu – dla wszystkich jego sąsiadów ta sama.
	private Vector3 PozPrev(ref NetLane lane, byte off)
	{
		if (posOk_ && posOff_ == off) return pos_;
		pos_ = lane.CalculatePosition((float)(int)off * (1f / 255f));
		posOff_ = off; posOk_ = true;
		return pos_;
	}

	private static LaneEndTransitionGroup Grupa(VehicleInfo.VehicleType v)
	{
		var g = LaneEndTransitionGroup.None;
		if ((v & (VehicleInfo.VehicleType.Car | VehicleInfo.VehicleType.Trolleybus)) != 0) g |= LaneEndTransitionGroup.Road;
		if ((v & (VehicleInfo.VehicleType.Metro | VehicleInfo.VehicleType.Train | VehicleInfo.VehicleType.Tram | VehicleInfo.VehicleType.Monorail)) != 0) g |= LaneEndTransitionGroup.Track;
		return g;
	}

	private bool KatSkretu(ref NetSegment sourceSegment, ref NetSegment targetSegment, ushort nodeId)
	{
		float num = 1f;
		if (!targetSegment.m_overridePathFindDirectionLimit)
			num = 0.01f - Mathf.Min(infos_[sourceSegment.m_infoIndex].m_maxTurnAngleCos, infos_[targetSegment.m_infoIndex].m_maxTurnAngleCos);
		if ((targetSegment.m_flags2 & NetSegment.Flags2.ForbidTurn) != 0 && (nodeBuffer_[nodeId].m_flags & NetNode.Flags.End) == 0)
			num = -0.99f;
		if (num < 1f)
		{
			Vector3 direction = sourceSegment.GetDirection(nodeId);
			Vector3 direction2 = targetSegment.GetDirection(nodeId);
			return VectorUtils.DotXZ(direction, direction2) < num;
		}
		return true;
	}

	// Mathf.RoundToInt (zaokrąglanie do parzystej) bez wywołania Math.Round.
	private static int Zaokr(float f)
	{
		if (!(f >= 0f && f < 1000000f)) return Mathf.RoundToInt(f);
		int i = (int)f;
		float r = f - i;
		if (r > 0.5f || (r == 0.5f && (i & 1) != 0)) i++;
		return i;
	}

	private void AddBufferItem(ref BufferItem item, PathUnit.Position target)
	{
		ref Loc l = ref loc_[item.LaneId];
		uint num = l.znak;
		int num3 = (int)(num & 0xFFFF);
		int num6;
		if (num >> 16 == znacznik_)
		{
			if (item.ComparisonValue >= l.koszt) return;
			int num4 = num3 >> 6;
			int num5 = num3 & -64;
			if (num4 < bufferMinPos_ || (num4 == bufferMinPos_ && num5 < bufferMin_[num4])) return;
			num6 = Math.Max(Zaokr(item.ComparisonValue * 1024f), bufferMinPos_);
			if (num6 == num4)
			{
				buffer_[num3] = item;
				l.cel = target; l.koszt = item.ComparisonValue;
				return;
			}
			int num7 = (num4 << 6) | bufferMax_[num4]--;
			ref BufferItem ostatni = ref buffer_[num7];
			ref Loc lo = ref loc_[ostatni.LaneId];
			lo.znak = num; lo.koszt = ostatni.ComparisonValue;
			buffer_[num3] = ostatni;
			l.koszt = ostatni.ComparisonValue;   // jak w oryginale: porównanie idzie po zawartości kolejki
		}
		else
		{
			num6 = Math.Max(Zaokr(item.ComparisonValue * 1024f), bufferMinPos_);
		}
		if (num6 >= 1024 || num6 < 0) return;
		while (bufferMax_[num6] == 63)
		{
			num6++;
			if (num6 == 1024) return;
		}
		if (num6 > bufferMaxPos_) bufferMaxPos_ = num6;
		num3 = (num6 << 6) | ++bufferMax_[num6];
		buffer_[num3] = item;
		l.znak = (znacznik_ << 16) | (uint)num3;
		l.koszt = item.ComparisonValue;
		l.cel = target;
	}

	private bool Szukaj(uint unit, ref PathUnit data)
	{
		globalConf_ = GlobalConfig.Instance;
		savedGameOptions_ = SavedGameOptions.Instance;

		segmentBuffer_ = Singleton<NetManager>.instance.m_segments.m_buffer;
		laneBuffer_ = Singleton<NetManager>.instance.m_lanes.m_buffer;
		nodeBuffer_ = Singleton<NetManager>.instance.m_nodes.m_buffer;
		laneTypes_ = (NetInfo.LaneType)data.m_laneTypes;
		vehicleTypes_ = (VehicleInfo.VehicleType)data.m_vehicleTypes;
		vehicleCategory_ = (VehicleInfo.VehicleCategory)data.m_vehicleCategories;
		maxLength_ = data.m_length;

		pathRandomizer_ = new Randomizer(unit);
		carBanMask_ = NetSegment.Flags.CarBan;
		isHeavyVehicle_ = (data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_IS_HEAVY) != 0;
		if (isHeavyVehicle_)
		{
			carBanMask_ |= NetSegment.Flags.HeavyBan;
		}
		if ((data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_COMBUSTION) != 0)
		{
			carBanMask_ |= NetSegment.Flags.WaitingPath;
		}
		ignoreBlocked_ = (data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_IGNORE_BLOCKED) != 0;
		stablePath_ = (data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_STABLE_PATH) != 0;
		randomParking_ = (data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_RANDOM_PARKING) != 0;
		transportVehicle_ = (laneTypes_ & NetInfo.LaneType.TransportVehicle) != 0;
		ignoreCost_ = stablePath_ || (data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_IGNORE_COST) != 0;
		disableMask_ = NetSegment.Flags.Collapsed | NetSegment.Flags.PathFailed;
		if ((data.m_simulationFlags & PathUnit.SimulationFlags.FLAG_IGNORE_FLOODED) == 0)
		{
			disableMask_ |= NetSegment.Flags.Flooded;
		}
		allowedPathVehicleTypes_ = queueItem_.vehicleType;
		if ((laneTypes_ & NetInfo.LaneType.Vehicle) != 0)
		{
			laneTypes_ |= NetInfo.LaneType.TransportVehicle;
			if ((laneTypes_ & NetInfo.LaneType.CargoVehicle) != 0)
			{
				allowedPathVehicleTypes_ |= VehicleTypesToMixedCargoExtVehicle(vehicleTypes_);
			}
		}
		isRoadVehicle_ = (queueItem_.vehicleType & ExtVehicleType.RoadVehicle) != 0;
		isLaneArrowObeyingEntity_ = (!savedGameOptions_.relaxedBusses || queueItem_.vehicleType != ExtVehicleType.Bus) && (vehicleTypes_ & VehicleInfo.VehicleType.Car) != 0 && (queueItem_.vehicleType & (ExtVehicleType.PassengerCar | ExtVehicleType.Bus | ExtVehicleType.Taxi | ExtVehicleType.CargoTruck | ExtVehicleType.Service)) != 0;
		grupa_ = Grupa(vehicleTypes_);
		customSpeed_ = savedGameOptions_.customSpeedLimitsEnabled;
		int num = data.m_positionCount & 0xF;
		int num2 = data.m_positionCount >> 4;
		BufferItem bufferItem = default;
		if (data.m_position00.m_segment != 0 && num >= 1)
		{
			startSegmentA_ = data.m_position00.m_segment;
			startLaneA_ = PathManager.GetLaneID(data.m_position00);
			startOffsetA_ = data.m_position00.m_offset;
			bufferItem.LaneId = startLaneA_;
			bufferItem.Position = data.m_position00;
			GetLaneDirection(data.m_position00, out bufferItem.Direction, out bufferItem.LanesUsed, out bufferItem.VehiclesUsed);
			bufferItem.ComparisonValue = 0f;
			bufferItem.Duration = 0f;
		}
		else
		{
			startSegmentA_ = 0;
			startLaneA_ = 0u;
			startOffsetA_ = 0;
		}
		BufferItem bufferItem2 = default;
		if (data.m_position02.m_segment != 0 && num >= 3)
		{
			startSegmentB_ = data.m_position02.m_segment;
			startLaneB_ = PathManager.GetLaneID(data.m_position02);
			startOffsetB_ = data.m_position02.m_offset;
			bufferItem2.LaneId = startLaneB_;
			bufferItem2.Position = data.m_position02;
			GetLaneDirection(data.m_position02, out bufferItem2.Direction, out bufferItem2.LanesUsed, out bufferItem2.VehiclesUsed);
			bufferItem2.ComparisonValue = 0f;
			bufferItem2.Duration = 0f;
		}
		else
		{
			startSegmentB_ = 0;
			startLaneB_ = 0u;
			startOffsetB_ = 0;
		}
		BufferItem bufferItem3 = default;
		if (data.m_position01.m_segment != 0 && num >= 2)
		{
			endLaneA_ = PathManager.GetLaneID(data.m_position01);
			bufferItem3.LaneId = endLaneA_;
			bufferItem3.Position = data.m_position01;
			GetLaneDirection(data.m_position01, out bufferItem3.Direction, out bufferItem3.LanesUsed, out bufferItem3.VehiclesUsed);
			bufferItem3.MethodDistance = 0.01f;
			bufferItem3.ComparisonValue = 0f;
			bufferItem3.Duration = 0f;
		}
		else
		{
			endLaneA_ = 0u;
		}
		BufferItem bufferItem4 = default;
		if (data.m_position03.m_segment != 0 && num >= 4)
		{
			endLaneB_ = PathManager.GetLaneID(data.m_position03);
			bufferItem4.LaneId = endLaneB_;
			bufferItem4.Position = data.m_position03;
			GetLaneDirection(data.m_position03, out bufferItem4.Direction, out bufferItem4.LanesUsed, out bufferItem4.VehiclesUsed);
			bufferItem4.MethodDistance = 0.01f;
			bufferItem4.ComparisonValue = 0f;
			bufferItem4.Duration = 0f;
		}
		else
		{
			endLaneB_ = 0u;
		}
		if (data.m_position11.m_segment != 0 && num2 >= 1)
		{
			vehicleLane_ = PathManager.GetLaneID(data.m_position11);
			vehicleOffset_ = data.m_position11.m_offset;
		}
		else
		{
			vehicleLane_ = 0u;
			vehicleOffset_ = 0;
		}
		BufferItem bufferItem5 = default;
		byte b = 0;
		bufferMinPos_ = 0;
		bufferMaxPos_ = -1;
		if (znacznik_ == 0)
		{
			for (int i = 0; i < loc_.Length; i++) loc_[i].znak = 4294901760u;
		}
		for (int j = 0; j < 1024; j++)
		{
			bufferMin_[j] = 0;
			bufferMax_[j] = -1;
		}
		if (bufferItem3.Position.m_segment != 0)
		{
			bufferMax_[0]++;
			buffer_[++bufferMaxPos_] = bufferItem3;
		}
		if (bufferItem4.Position.m_segment != 0)
		{
			bufferMax_[0]++;
			buffer_[++bufferMaxPos_] = bufferItem4;
		}
		bool flag = false;
		while (bufferMinPos_ <= bufferMaxPos_)
		{
			int num3 = bufferMin_[bufferMinPos_];
			int num4 = bufferMax_[bufferMinPos_];
			if (num3 > num4)
			{
				bufferMinPos_++;
				continue;
			}
			bufferMin_[bufferMinPos_] = num3 + 1;
			BufferItem bufferItem6 = buffer_[(bufferMinPos_ << 6) + num3];
			posOk_ = false; losOk_ = false; StatKrokow++;
			if (bufferItem6.Position.m_segment == bufferItem.Position.m_segment && bufferItem6.Position.m_lane == bufferItem.Position.m_lane)
			{
				if ((bufferItem6.Direction & NetInfo.Direction.Forward) != 0 && bufferItem6.Position.m_offset >= startOffsetA_)
				{
					bufferItem5 = bufferItem6;
					b = startOffsetA_;
					flag = true;
					break;
				}
				if ((bufferItem6.Direction & NetInfo.Direction.Backward) != 0 && bufferItem6.Position.m_offset <= startOffsetA_)
				{
					bufferItem5 = bufferItem6;
					b = startOffsetA_;
					flag = true;
					break;
				}
			}
			if (bufferItem6.Position.m_segment == bufferItem2.Position.m_segment && bufferItem6.Position.m_lane == bufferItem2.Position.m_lane)
			{
				if ((bufferItem6.Direction & NetInfo.Direction.Forward) != 0 && bufferItem6.Position.m_offset >= startOffsetB_)
				{
					bufferItem5 = bufferItem6;
					b = startOffsetB_;
					flag = true;
					break;
				}
				if ((bufferItem6.Direction & NetInfo.Direction.Backward) != 0 && bufferItem6.Position.m_offset <= startOffsetB_)
				{
					bufferItem5 = bufferItem6;
					b = startOffsetB_;
					flag = true;
					break;
				}
			}
			ref NetSegment reference = ref segmentBuffer_[bufferItem6.Position.m_segment];
			ref NetLane reference2 = ref laneBuffer_[bufferItem6.LaneId];
			ushort startNode = reference.m_startNode;
			ref NetNode reference3 = ref nodeBuffer_[startNode];
			ushort endNode = reference.m_endNode;
			ref NetNode reference4 = ref nodeBuffer_[endNode];
			if ((bufferItem6.Direction & NetInfo.Direction.Forward) != 0)
			{
				ProcessItemMain(bufferItem6, ref reference, ref laneBuffer_[bufferItem6.LaneId], startNode, ref reference3, 0, isMiddle: false, data.m_simulationFlags);
			}
			if ((bufferItem6.Direction & NetInfo.Direction.Backward) != 0)
			{
				ProcessItemMain(bufferItem6, ref reference, ref reference2, endNode, ref reference4, byte.MaxValue, isMiddle: false, data.m_simulationFlags);
			}
			int num5 = 0;
			ushort num6 = reference2.m_nodes;
			if (num6 == 0)
			{
				continue;
			}
			bool flag2 = ((reference3.m_flags | reference4.m_flags) & NetNode.Flags.Disabled) != 0;
			while (num6 != 0)
			{
				ref NetNode reference5 = ref nodeBuffer_[num6];
				NetInfo.Direction direction = NetInfo.Direction.None;
				byte laneOffset = reference5.m_laneOffset;
				if (laneOffset <= bufferItem6.Position.m_offset)
				{
					direction |= NetInfo.Direction.Forward;
				}
				if (laneOffset >= bufferItem6.Position.m_offset)
				{
					direction |= NetInfo.Direction.Backward;
				}
				if ((bufferItem6.Direction & direction) != 0 && (!flag2 || (reference5.m_flags & NetNode.Flags.Disabled) != 0))
				{
					ProcessItemMain(bufferItem6, ref reference, ref reference2, num6, ref reference5, laneOffset, isMiddle: true, data.m_simulationFlags);
				}
				num6 = reference5.m_nextLaneNode;
				if (++num5 == nodeBuffer_.Length)
				{
					break;
				}
			}
		}
		wynik_ = bufferItem5; wynikB_ = b; koniecA_ = bufferItem3; koniecB_ = bufferItem4;
		return flag;
	}

	private void Zapisz(uint unit)
	{
		BufferItem bufferItem5 = wynik_, bufferItem3 = koniecA_, bufferItem4 = koniecB_;
		byte b = wynikB_;
		float num7 = ((laneTypes_ != NetInfo.LaneType.Pedestrian && (laneTypes_ & NetInfo.LaneType.Pedestrian) != 0) ? bufferItem5.Duration : bufferItem5.MethodDistance);
		pathUnits_.m_buffer[unit].m_length = num7;
		pathUnits_.m_buffer[unit].m_speed = (byte)Mathf.Clamp(bufferItem5.MethodDistance * 100f / Mathf.Max(0.01f, bufferItem5.Duration), 0f, 255f);
		pathUnits_.m_buffer[unit].m_laneTypes = (byte)bufferItem5.LanesUsed;
		pathUnits_.m_buffer[unit].m_vehicleTypes = (uint)bufferItem5.VehiclesUsed;
		uint num8 = unit;
		int num9 = 0;
		int num10 = 0;
		PathUnit.Position position = bufferItem5.Position;
		if ((position.m_segment != bufferItem3.Position.m_segment || position.m_lane != bufferItem3.Position.m_lane || position.m_offset != bufferItem3.Position.m_offset) && (position.m_segment != bufferItem4.Position.m_segment || position.m_lane != bufferItem4.Position.m_lane || position.m_offset != bufferItem4.Position.m_offset))
		{
			if (b != position.m_offset)
			{
				PathUnit.Position position2 = position;
				position2.m_offset = b;
				pathUnits_.m_buffer[num8].SetPosition(num9++, position2);
			}
			pathUnits_.m_buffer[num8].SetPosition(num9++, position);
			position = loc_[bufferItem5.LaneId].cel;
		}
		for (int k = 0; k < pathUnits_.m_buffer.Length; k++)
		{
			pathUnits_.m_buffer[num8].SetPosition(num9++, position);
			if ((position.m_segment == bufferItem3.Position.m_segment && position.m_lane == bufferItem3.Position.m_lane && position.m_offset == bufferItem3.Position.m_offset) || (position.m_segment == bufferItem4.Position.m_segment && position.m_lane == bufferItem4.Position.m_lane && position.m_offset == bufferItem4.Position.m_offset))
			{
				pathUnits_.m_buffer[num8].m_positionCount = (byte)num9;
				num10 += num9;
				if (num10 != 0)
				{
					num8 = pathUnits_.m_buffer[unit].m_nextPathUnit;
					num9 = pathUnits_.m_buffer[unit].m_positionCount;
					int num11 = 0;
					while (num8 != 0)
					{
						pathUnits_.m_buffer[num8].m_length = num7 * (float)(num10 - num9) / (float)num10;
						num9 += pathUnits_.m_buffer[num8].m_positionCount;
						num8 = pathUnits_.m_buffer[num8].m_nextPathUnit;
						if (++num11 >= pathUnits_.m_buffer.Length)
						{
							Debug.LogError("[Watki] trasy: zapętlona lista");
							break;
						}
					}
				}
				pathUnits_.m_buffer[unit].m_pathFindFlags |= 4;
				return;
			}
			if (num9 == 12)
			{
				uint item;
				lock (bufferLock_)
				{
					if (!pathUnits_.CreateItem(out item, ref pathRandomizer_))
					{
						pathUnits_.m_buffer[unit].m_pathFindFlags |= 8;
						return;
					}
					pathUnits_.m_buffer[item] = pathUnits_.m_buffer[num8];
					pathUnits_.m_buffer[item].m_referenceCount = 1;
					pathUnits_.m_buffer[item].m_pathFindFlags = 4;
					pathUnits_.m_buffer[num8].m_nextPathUnit = item;
					pathUnits_.m_buffer[num8].m_positionCount = (byte)num9;
					pathUnits_.m_buffer[num8].m_laneTypes = (byte)bufferItem5.LanesUsed;
					pathUnits_.m_buffer[num8].m_vehicleTypes = (uint)bufferItem5.VehiclesUsed;
					num10 += num9;
					Singleton<PathManager>.instance.m_pathUnitCount = (int)(pathUnits_.ItemCount() - 1);
				}
				num8 = item;
				num9 = 0;
			}
			uint laneID = PathManager.GetLaneID(position);
			position = loc_[laneID].cel;
		}
		pathUnits_.m_buffer[unit].m_pathFindFlags |= 8;
	}

	private void ProcessItemMain(BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, ushort nextNodeId, ref NetNode nextNode, byte connectOffset, bool isMiddle, PathUnit.SimulationFlags simulationFlags)
	{

		ushort segment = item.Position.m_segment;
		byte lane = item.Position.m_lane;
		bool flag = false;
		bool flag2 = false;
		bool flag3 = false;
		bool flag4 = false;
		bool flag5 = false;
		int laneIndexFromInner = 0;
		float num = 1f;
		float prevLaneSpeed = 1f;
		NetInfo info = infos_[prevSegment.m_infoIndex];
		if (lane < info.m_lanes.Length)
		{
			NetInfo.Lane lane2 = info.m_lanes[item.Position.m_lane];
			flag = lane2.m_laneType == NetInfo.LaneType.Pedestrian;
			flag2 = lane2.m_laneType == NetInfo.LaneType.Vehicle && (lane2.m_vehicleType & vehicleTypes_) == VehicleInfo.VehicleType.Bicycle;
			flag3 = lane2.m_centerPlatform;
			flag4 = lane2.m_elevated;
			flag5 = (lane2.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0 && (lane2.m_vehicleType & VehicleInfo.VehicleType.Car) != 0;
			num = Predkosc(item.LaneId, lane2);
			if (!(num > 0f))
			{
				num = 1f;
			}
			prevLaneSpeed = CalculateLaneSpeed(num, connectOffset, item.Position.m_offset, ref prevSegment, lane2);
			laneIndexFromInner = (((lane2.m_finalDirection & NetInfo.Direction.Forward) == 0) ? (lane2.m_similarLaneCount - lane2.m_similarLaneIndex - 1) : lane2.m_similarLaneIndex);
		}
		if (isMiddle)
		{
			for (int i = 0; i < 8; i++)
			{
				ushort segment2 = nextNode.GetSegment(i);
				if (segment2 != 0)
				{
					ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: true, segment2, ref segmentBuffer_[segment2], ref laneIndexFromInner, connectOffset, !flag, flag, simulationFlags);
				}
			}
		}
		else if (flag)
		{
			if (!flag4)
			{
				bool flag6 = info.IsPedestrianZoneOrPublicTransportRoad();
				if (nextNode.Info.m_class.m_service != ItemClass.Service.Beautification)
				{
					bool flag7 = (nextNode.m_flags & (NetNode.Flags.End | NetNode.Flags.Bend | NetNode.Flags.Junction)) != 0;
					bool flag8 = flag3 && (nextNode.m_flags & (NetNode.Flags.End | NetNode.Flags.Junction)) == 0;
					ushort num2 = segment;
					ushort num3 = segment;
					prevSegment.GetLeftAndRightLanes(nextNodeId, NetInfo.LaneType.Pedestrian, VehicleInfo.VehicleType.None, VehicleInfo.VehicleCategory.None, lane, flag8, out var leftIndex, out var rightIndex, out var leftLane, out var rightLane);
					if (leftLane == 0 || rightLane == 0)
					{
						prevSegment.GetLeftAndRightSegments(nextNodeId, out var leftSegment, out var rightSegment);
						int num4 = 0;
						int leftIndex2;
						uint leftLane2;
						while (leftSegment != 0 && leftSegment != segment && leftLane == 0)
						{
							ref NetSegment reference = ref segmentBuffer_[leftSegment];
							reference.GetLeftAndRightLanes(nextNodeId, NetInfo.LaneType.Pedestrian, VehicleInfo.VehicleType.None, VehicleInfo.VehicleCategory.None, -1, flag8, out leftIndex2, out var rightIndex2, out leftLane2, out var rightLane2);
							if (rightLane2 != 0)
							{
								num2 = leftSegment;
								leftIndex = rightIndex2;
								leftLane = rightLane2;
								break;
							}
							if (!junctionManager.IsPedestrianCrossingAllowed(leftSegment, reference.m_startNode == nextNodeId))
							{
								break;
							}
							leftSegment = reference.GetLeftSegment(nextNodeId);
							if (++num4 == 8)
							{
								break;
							}
						}
						num4 = 0;
						while (rightSegment != 0 && rightSegment != segment && rightLane == 0)
						{
							ref NetSegment reference2 = ref segmentBuffer_[rightSegment];
							reference2.GetLeftAndRightLanes(nextNodeId, NetInfo.LaneType.Pedestrian, VehicleInfo.VehicleType.None, VehicleInfo.VehicleCategory.None, -1, flag8, out var leftIndex3, out leftIndex2, out var leftLane3, out leftLane2);
							if (leftLane3 != 0)
							{
								num3 = rightSegment;
								rightIndex = leftIndex3;
								rightLane = leftLane3;
								break;
							}
							if (!junctionManager.IsPedestrianCrossingAllowed(rightSegment, reference2.m_startNode == nextNodeId))
							{
								break;
							}
							rightSegment = reference2.GetRightSegment(nextNodeId);
							if (++num4 == 8)
							{
								break;
							}
						}
					}
					if (leftLane != 0 && ((num2 != segment) | flag7 | flag8) && (!flag6 || !infos_[segmentBuffer_[num2].m_infoIndex].IsPedestrianZoneOrPublicTransportRoad()))
					{
						ProcessItemPedBicycle(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, num2, ref segmentBuffer_[num2], nextNodeId, ref nextNode, leftIndex, leftLane, ref laneBuffer_[leftLane], connectOffset, connectOffset);
					}
					if (rightLane != 0 && rightLane != leftLane && ((num3 != segment) | flag7 | flag8) && (!flag6 || !infos_[segmentBuffer_[num3].m_infoIndex].IsPedestrianZoneOrPublicTransportRoad()))
					{
						ProcessItemPedBicycle(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, num3, ref segmentBuffer_[num3], nextNodeId, ref nextNode, rightIndex, rightLane, ref laneBuffer_[rightLane], connectOffset, connectOffset);
					}
					if ((vehicleTypes_ & VehicleInfo.VehicleType.Bicycle) != 0 && prevSegment.GetClosestLane(item.Position.m_lane, NetInfo.LaneType.Vehicle, VehicleInfo.VehicleType.Bicycle, VehicleInfo.VehicleCategory.All, out var laneIndex, out var laneID))
					{
						ProcessItemPedBicycle(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, segment, ref prevSegment, nextNodeId, ref nextNode, laneIndex, laneID, ref laneBuffer_[laneID], connectOffset, connectOffset);
					}
					if (flag6 && (!savedGameOptions_.parkingAI || queueItem_.vehicleType != ExtVehicleType.PassengerCar || queueItem_.pathType != ExtPathType.DrivingOnly))
					{
						for (int j = 0; j < 8; j++)
						{
							ushort segment3 = nextNode.GetSegment(j);
							if (segment3 != 0 && segment3 != segment)
							{
								ref NetSegment reference3 = ref segmentBuffer_[segment3];
								if (infos_[reference3.m_infoIndex].IsPedestrianZoneOrPublicTransportRoad())
								{
									ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment3, ref reference3, ref laneIndexFromInner, connectOffset, enableVehicle: false, enablePedestrian: true, simulationFlags);
								}
							}
						}
					}
				}
				else
				{
					for (int k = 0; k < 8; k++)
					{
						ushort segment4 = nextNode.GetSegment(k);
						if (segment4 != 0 && segment4 != segment)
						{
							ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment4, ref segmentBuffer_[segment4], ref laneIndexFromInner, connectOffset, enableVehicle: false, enablePedestrian: true, simulationFlags);
						}
					}
				}
				NetInfo.LaneType laneType = laneTypes_ & ~NetInfo.LaneType.Pedestrian;
				VehicleInfo.VehicleType vehicleType = vehicleTypes_ & ~VehicleInfo.VehicleType.Bicycle;
				if ((item.LanesUsed & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
				{
					laneType &= ~(NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle);
				}
				bool flag9 = true;
				if (savedGameOptions_.parkingAI && queueItem_.vehicleType == ExtVehicleType.PassengerCar && (vehicleType & VehicleInfo.VehicleType.Car) != 0 && (laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
				{
					if ((item.LanesUsed & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
					{
						flag9 = false;
					}
					else if ((item.LanesUsed & NetInfo.LaneType.PublicTransport) == 0)
					{
						flag9 = item.LaneId == endLaneA_ || item.LaneId == endLaneB_;
					}
				}
				if (flag9 && laneType != NetInfo.LaneType.None && vehicleType != VehicleInfo.VehicleType.None && prevSegment.GetClosestLane(lane, laneType, vehicleType, vehicleCategory_, out var laneIndex2, out var laneID2))
				{
					NetInfo.Lane lane3 = info.m_lanes[laneIndex2];
					byte connectOffset2 = (byte)(((prevSegment.m_flags & NetSegment.Flags.Invert) != 0 == ((lane3.m_finalDirection & NetInfo.Direction.Backward) != 0)) ? 1u : 254u);
					BufferItem item2 = item;
					if (randomParking_)
					{
						item2.ComparisonValue += (float)pathRandomizer_.Int32(300u) / maxLength_;
					}
					ProcessItemPedBicycle(ref item2, ref prevSegment, ref prevLane, num, prevLaneSpeed, segment, ref prevSegment, nextNodeId, ref nextNode, laneIndex2, laneID2, ref laneBuffer_[laneID2], connectOffset2, 128);
				}
			}
		}
		else
		{
			bool flag10 = nextNode.Info.m_class.m_service == ItemClass.Service.Beautification;
			bool flag11 = (laneTypes_ & NetInfo.LaneType.Pedestrian) != 0;
			bool flag12 = false;
			byte b = 0;
			if (flag11)
			{
				if (flag2)
				{
					b = connectOffset;
					flag12 = flag10;
				}
				else if (vehicleLane_ != 0)
				{
					if (vehicleLane_ != item.LaneId)
					{
						flag11 = false;
					}
					else
					{
						b = vehicleOffset_;
					}
				}
				else if (stablePath_)
				{
					b = 128;
				}
				else if (savedGameOptions_.parkingAI)
				{
					if (((queueItem_.pathType == ExtPathType.WalkingOnly) & flag5) || (queueItem_.pathType == ExtPathType.DrivingOnly && queueItem_.vehicleType == ExtVehicleType.PassengerCar && ((item.Position.m_segment != startSegmentA_ && item.Position.m_segment != startSegmentB_) || !flag5)))
					{
						flag11 = false;
					}
					else
					{
						b = (byte)pathRandomizer_.UInt32(1u, 254u);
					}
				}
				else
				{
					b = (byte)pathRandomizer_.UInt32(1u, 254u);
				}
			}
			if (((laneTypes_ & NetInfo.LaneType.CargoVehicle) == 0 || BelongsToFerryNetwork(ref nextNode)) && (vehicleTypes_ & VehicleInfo.VehicleType.Ferry) != 0)
			{
				bool flag13 = (nextNode.m_flags & (NetNode.Flags.End | NetNode.Flags.Bend | NetNode.Flags.Junction)) != 0;
				for (int l = 0; l < 8; l++)
				{
					ushort segment5 = nextNode.GetSegment(l);
					if (segment5 != 0 && segment5 != segment)
					{
						ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment5, ref segmentBuffer_[segment5], ref laneIndexFromInner, connectOffset, enableVehicle: true, flag12, simulationFlags);
					}
				}
				if (flag13)
				{
					ushort segment5 = segment;
					ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment5, ref segmentBuffer_[segment5], ref laneIndexFromInner, connectOffset, enableVehicle: true, enablePedestrian: false, simulationFlags);
				}
			}
			else if ((simulationFlags & PathUnit.SimulationFlags.FLAG_IGNORE_CLOSED) == 0 && (nextNode.m_flags2 & NetNode.Flags2.EventClosed) != 0 && (segmentBuffer_[item.Position.m_segment].m_flags2 & NetSegment.Flags2.EventClosed) == 0)
			{
				ushort segment5 = item.Position.m_segment;
				ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment5, ref segmentBuffer_[segment5], ref laneIndexFromInner, connectOffset, enableVehicle: true, enablePedestrian: false, simulationFlags);
			}
			else
			{
				bool flag14 = false;
				bool flag15 = false;
				uint num5 = 0u;
				bool flag16 = nextNodeId == prevSegment.m_startNode;
				if (flag16 || nextNodeId == prevSegment.m_endNode)
				{
					num5 = routingManager.GetLaneEndRoutingIndex(item.LaneId, flag16);
					flag15 = laneRoutings_[num5].routed;
				}
				VehicleInfo.VehicleCategory vehicleCategory = VehicleInfo.VehicleCategory.None;
				if (flag12 || !flag15)
				{
					ushort segment5 = prevSegment.GetRightSegment(nextNodeId);
					for (int m = 0; m < 8; m++)
					{
						if (segment5 == 0)
						{
							break;
						}
						if (segment5 == segment)
						{
							break;
						}
						if (ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, ref nextNode, isMiddle: false, segment5, ref segmentBuffer_[segment5], ref laneIndexFromInner, connectOffset, !flag15, flag12, simulationFlags))
						{
							flag14 = true;
						}
						vehicleCategory |= infos_[segmentBuffer_[segment5].m_infoIndex].m_vehicleCategories & VehicleInfo.VehicleCategory.RoadTransport;
						segment5 = segmentBuffer_[segment5].GetRightSegment(nextNodeId);
					}
				}
				float segmentSelectionCost = 1f;
				float laneSelectionCost = 1f;
				float laneChangingCost = 1f;
				bool enableAdvancedAI = false;
				if (((savedGameOptions_.advancedAI & flag15) && isRoadVehicle_) & flag5)
				{
					enableAdvancedAI = true;
					if (!stablePath_)
					{
						CalculateAdvancedAiCostFactors(ref item, ref prevSegment, ref prevLane, nextNodeId, ref nextNode, ref segmentSelectionCost, ref laneSelectionCost, ref laneChangingCost);
					}
				}
				if (flag15)
				{
					flag14 = false;
					if (ProcessItemRouted(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, enableAdvancedAI, laneChangingCost, segmentSelectionCost, laneSelectionCost, nextNodeId, ref nextNode, isMiddle: false, ref segRoutings_[segment], laneRoutings_[num5].transitions, connectOffset, laneIndexFromInner, simulationFlags))
					{
						flag14 = true;
					}
				}
				else if (!flag14)
				{
					flag14 = (nextNode.m_flags & (NetNode.Flags.End | NetNode.Flags.OneWayOut)) != 0;
				}
				VehicleInfo.VehicleCategory vehicleCategory2 = infos_[segmentBuffer_[item.Position.m_segment].m_infoIndex].m_vehicleCategories & VehicleInfo.VehicleCategory.RoadTransport;
				if (!flag15 && (vehicleCategory & vehicleCategory2) != vehicleCategory2)
				{
					flag14 = true;
				}
				if (flag14 && (vehicleTypes_ & (VehicleInfo.VehicleType.Tram | VehicleInfo.VehicleType.Trolleybus)) == 0)
				{
					ProcessItemCosts(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, enableAdvancedAI: false, 0f, nextNodeId, ref nextNode, isMiddle: false, segment, ref prevSegment, segmentSelectionCost, laneSelectionCost, BRAK, 0u, (byte)0, ref laneIndexFromInner, connectOffset, enableVehicle: true, enablePedestrian: false, simulationFlags);
				}
			}
			if (flag11 && prevSegment.GetClosestLane(item.Position.m_lane, NetInfo.LaneType.Pedestrian, vehicleTypes_, vehicleCategory_, out var laneIndex3, out var laneID3))
			{
				ProcessItemPedBicycle(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, segment, ref prevSegment, nextNodeId, ref nextNode, laneIndex3, laneID3, ref laneBuffer_[laneID3], b, b);
			}
		}
		if (nextNode.m_lane != 0)
		{
			bool targetDisabled = (nextNode.m_flags & (NetNode.Flags.Disabled | NetNode.Flags.DisableOnlyMiddle)) == NetNode.Flags.Disabled;
			ushort segment6 = laneBuffer_[nextNode.m_lane].m_segment;
			if (segment6 != 0 && segment6 != segment)
			{
				ProcessItemPublicTransport(ref item, ref prevSegment, ref prevLane, num, prevLaneSpeed, nextNodeId, targetDisabled, segment6, ref segmentBuffer_[segment6], nextNode.m_lane, nextNode.m_laneOffset, connectOffset);
			}
		}
	}

	private void ProcessItemPublicTransport(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, float prevMaxSpeed, float prevLaneSpeed, ushort nextNodeId, bool targetDisabled, ushort nextSegmentId, ref NetSegment nextSegment, uint nextLaneId, byte offset, byte connectOffset)
	{
		if ((nextSegment.m_flags & disableMask_) != 0 || (targetDisabled && ((nodeBuffer_[nextSegment.m_startNode].m_flags | nodeBuffer_[nextSegment.m_endNode].m_flags) & NetNode.Flags.Disabled) == 0))
		{
			return;
		}
		NetInfo info = infos_[nextSegment.m_infoIndex];
		NetInfo info2 = infos_[prevSegment.m_infoIndex];
		int num = info.m_lanes.Length;
		NetInfo.LaneType laneType = NetInfo.LaneType.None;
		if (item.Position.m_lane < info2.m_lanes.Length)
		{
			laneType = info2.m_lanes[item.Position.m_lane].m_laneType;
			if ((laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
			{
				laneType = NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle;
			}
		}
		float num2 = ((laneType != NetInfo.LaneType.PublicTransport) ? prevSegment.m_averageLength : prevLane.m_length);
		float num3 = (float)Mathf.Abs(connectOffset - item.Position.m_offset) * (1f / 255f) * num2;
		float num4 = item.MethodDistance + num3;
		float num5 = item.ComparisonValue + num3 / (prevLaneSpeed * maxLength_);
		float num6 = item.Duration + num3 / prevMaxSpeed;
		Vector3 b = PozPrev(ref prevLane, connectOffset);
		if (!ignoreCost_)
		{
			int ticketCost = prevLane.m_ticketCost;
			if (ticketCost != 0)
			{
				num5 += (float)(ticketCost * pathRandomizer_.Int32(2000u)) * 3.9215686E-07f;
			}
		}
		int num7 = 0;
		uint num8 = nextSegment.m_lanes;
		while (true)
		{
			if (num7 < num && num8 != 0)
			{
				if (nextLaneId == num8)
				{
					break;
				}
				num8 = laneBuffer_[num8].m_nextLane;
				num7++;
				continue;
			}
			return;
		}
		NetInfo.Lane lane = info.m_lanes[num7];
		if (!Typ(lane, laneTypes_, vehicleTypes_, vehicleCategory_))
		{
			return;
		}
		float num9 = Odl(laneBuffer_[nextLaneId].CalculatePosition((float)(int)offset * (1f / 255f)), b);
		BufferItem item2 = new BufferItem
		{
			Position =
			{
				m_segment = nextSegmentId,
				m_lane = (byte)num7,
				m_offset = offset
			}
		};
		if ((lane.m_laneType & laneType) == 0)
		{
			item2.MethodDistance = 0f;
		}
		else
		{
			item2.MethodDistance = num4 + num9;
		}
		if (lane.m_laneType == NetInfo.LaneType.Pedestrian && !(item2.MethodDistance < globalConf_.PathFinding.MaxWalkingDistance) && !stablePath_)
		{
			return;
		}
		float num10 = Predkosc(nextLaneId, lane);
		if (!(num10 > 0f))
		{
			num10 = 1f;
		}
		float num11 = num9;
		if (!stablePath_ && (lane.m_vehicleType & VehicleInfo.VehicleType.Plane) != 0)
		{
			num11 *= (float)new Randomizer(pathFindIndex_ ^ nextLaneId).Int32(10000u) * 0.001f;
		}
		float num12 = num11 / ((prevMaxSpeed + num10) * 0.5f * maxLength_);
		float num13 = num9 / ((prevMaxSpeed + num10) * 0.5f);
		item2.Direction = (((nextSegment.m_flags & NetSegment.Flags.Invert) != 0) ? NetInfo.InvertDirection(lane.m_finalDirection) : lane.m_finalDirection);
		if (nextLaneId == startLaneA_)
		{
			if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetA_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetA_))
			{
				return;
			}
			float num14 = CalculateLaneSpeed(num10, startOffsetA_, item2.Position.m_offset, ref nextSegment, lane);
			float num15 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetA_) * (1f / 255f);
			num12 += num15 * nextSegment.m_averageLength / (num14 * maxLength_);
			num13 += num15 * nextSegment.m_averageLength / num14;
		}
		if (nextLaneId == startLaneB_)
		{
			if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetB_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetB_))
			{
				return;
			}
			float num16 = CalculateLaneSpeed(num10, startOffsetB_, item2.Position.m_offset, ref nextSegment, lane);
			float num17 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetB_) * (1f / 255f);
			num12 += num17 * nextSegment.m_averageLength / (num16 * maxLength_);
			num13 += num17 * nextSegment.m_averageLength / num16;
		}
		item2.ComparisonValue = num5 + num12;
		item2.Duration = num6 + num13;
		item2.LaneId = nextLaneId;
		item2.LanesUsed = item.LanesUsed | lane.m_laneType;
		item2.VehiclesUsed = item.VehiclesUsed | lane.m_vehicleType;
		item2.TrafficRand = item.TrafficRand;
		AddBufferItem(ref item2, item.Position);
	}

	private bool ProcessItemCosts(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, float prevMaxSpeed, float prevLaneSpeed, ushort nextNodeId, ref NetNode nextNode, bool isMiddle, ushort nextSegmentId, ref NetSegment nextSegment, ref int laneIndexFromInner, byte connectOffset, bool enableVehicle, bool enablePedestrian, PathUnit.SimulationFlags simulationFlags)
	{
		return ProcessItemCosts(ref item, ref prevSegment, ref prevLane, prevMaxSpeed, prevLaneSpeed, enableAdvancedAI: false, 0f, nextNodeId, ref nextNode, isMiddle, nextSegmentId, ref nextSegment, 1f, 1f, BRAK, 0u, (byte)0, ref laneIndexFromInner, connectOffset, enableVehicle, enablePedestrian, simulationFlags);
	}

	private bool ProcessItemCosts(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, float prevMaxSpeed, float prevLaneSpeed, bool enableAdvancedAI, float laneChangingCost, ushort nextNodeId, ref NetNode nextNode, bool isMiddle, ushort nextSegmentId, ref NetSegment nextSegment, float segmentSelectionCost, float laneSelectionCost, int trIdx, uint trLane, byte trDist, ref int laneIndexFromInner, byte connectOffset, bool enableVehicle, bool enablePedestrian, PathUnit.SimulationFlags simulationFlags)
	{
		bool result = false;
		if ((nextSegment.m_flags & disableMask_) != 0)
		{
			return result;
		}

		NetInfo info = infos_[nextSegment.m_infoIndex];
		NetInfo info2 = infos_[prevSegment.m_infoIndex];
		int num = info.m_lanes.Length;
		NetInfo.Direction direction = ((nextNodeId != nextSegment.m_startNode) ? NetInfo.Direction.Forward : NetInfo.Direction.Backward);
		NetInfo.Direction direction2 = (((nextSegment.m_flags & NetSegment.Flags.Invert) == 0) ? direction : NetInfo.InvertDirection(direction));
		NetInfo.LaneType laneType = NetInfo.LaneType.None;
		VehicleInfo.VehicleType vehicleType = VehicleInfo.VehicleType.None;
		VehicleInfo.VehicleCategory vehicleCategory = VehicleInfo.VehicleCategory.None;
		if (item.Position.m_lane < info2.m_lanes.Length)
		{
			NetInfo.Lane obj = info2.m_lanes[item.Position.m_lane];
			laneType = obj.m_laneType;
			vehicleType = obj.m_vehicleType;
			vehicleCategory = Kat(obj);
		}
		bool flag = false;
		if (laneType == NetInfo.LaneType.Vehicle && (vehicleType & VehicleInfo.VehicleType.Car) == 0)
		{
			flag = !KatSkretu(ref prevSegment, ref nextSegment, nextNodeId);
		}
		float num2 = ((laneType != NetInfo.LaneType.PublicTransport) ? prevSegment.m_averageLength : prevLane.m_length);
		float num3 = (float)Mathf.Abs(connectOffset - item.Position.m_offset) * (1f / 255f) * num2;
		float num4 = item.MethodDistance + num3;
		float num5 = item.Duration + num3 / prevMaxSpeed;
		if (!stablePath_ && !enableAdvancedAI)
		{
			if (!losOk_)
			{
				los_ = new Randomizer((pathFindIndex_ << 16) | item.Position.m_segment).Int32(900, 1000 + prevSegment.m_trafficDensity * 10);
				losOk_ = true;
			}
			num3 *= (float)(los_ + pathRandomizer_.Int32(20u)) * 0.001f;
		}
		if ((laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0 && (vehicleType & vehicleTypes_) == VehicleInfo.VehicleType.Car && (prevSegment.m_flags & carBanMask_) != 0 && (!globalConf_.PathFinding.AllowTaxiInOldTownDistricts || (queueItem_.vehicleType & ExtVehicleType.Taxi) == 0) && (!globalConf_.PathFinding.AllowBusInOldTownDistricts || (queueItem_.vehicleType & ExtVehicleType.Bus) == 0))
		{
			num3 *= 7.5f;
		}
		if ((simulationFlags & PathUnit.SimulationFlags.FLAG_IGNORE_CLOSED) == 0 && (prevSegment.m_flags2 & NetSegment.Flags2.EventClosed) != 0)
		{
			return false;
		}
		if (transportVehicle_ && laneType == NetInfo.LaneType.TransportVehicle)
		{
			num3 *= 0.95f;
		}
		num3 *= segmentSelectionCost;
		num3 *= laneSelectionCost;
		float num6 = num3 / (prevLaneSpeed * maxLength_);
		float num7 = item.ComparisonValue;
		if (!enableAdvancedAI && !stablePath_)
		{
			num7 += num6;
		}
		int ticketCost = prevLane.m_ticketCost;
		if (!ignoreCost_ && ticketCost != 0)
		{
			num7 += (float)(ticketCost * pathRandomizer_.Int32(2000u)) * 3.9215686E-07f;
		}
		if ((laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
		{
			laneType = NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle;
		}
		Vector3 b = default; bool jestB = false;
		float prog = (num7 - num6 * 0.25f) * 0.9999f;
		bool odrzucaj = num6 >= 0f && (ignoreBlocked_ || (nextSegment.m_flags & NetSegment.Flags.Blocked) == 0);
		int num8 = laneIndexFromInner;
		bool flag2 = (nextNode.m_flags & NetNode.Flags.Transition) != 0;
		NetInfo.LaneType laneType2 = laneTypes_;
		VehicleInfo.VehicleType vehicleType2 = vehicleTypes_;
		VehicleInfo.VehicleCategory vehicleCategories = vehicleCategory_;
		if (!enableVehicle)
		{
			vehicleType2 &= VehicleInfo.VehicleType.Bicycle;
			if (vehicleType2 == VehicleInfo.VehicleType.None)
			{
				laneType2 &= ~(NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle);
			}
		}
		if (!enablePedestrian)
		{
			laneType2 &= ~NetInfo.LaneType.Pedestrian;
		}
		float publicTransportTransitionMinPenalty = globalConf_.PathFinding.PublicTransportTransitionMinPenalty;
		float publicTransportTransitionMaxPenalty = globalConf_.PathFinding.PublicTransportTransitionMaxPenalty;
		bool flag3 = savedGameOptions_.realisticPublicTransport && !stablePath_ && (laneType2 & (NetInfo.LaneType.Pedestrian | NetInfo.LaneType.PublicTransport)) == (NetInfo.LaneType.Pedestrian | NetInfo.LaneType.PublicTransport) && publicTransportTransitionMinPenalty >= 0f && publicTransportTransitionMaxPenalty > publicTransportTransitionMinPenalty;
		int i = 0;
		uint num9 = nextSegment.m_lanes;
		int num10 = num - 1;
		byte b2 = 0;
		if (trIdx != BRAK)
		{

			if (trIdx < 0 || trIdx > num10)
			{
				return result;
			}
			i = trIdx;
			num9 = trLane;
			num10 = i;
			b2 = trDist;
		}
		for (; i <= num10 && num9 != 0; i++)
		{
			NetInfo.Lane lane = info.m_lanes[i];
			if ((lane.m_finalDirection & direction2) != 0)
			{
				if (Typ(lane, laneType2, vehicleType2, vehicleCategories) && (nextSegmentId != item.Position.m_segment || i != item.Position.m_lane))
				{
					if (flag && lane.m_laneType == NetInfo.LaneType.Vehicle && (lane.m_vehicleType & VehicleInfo.VehicleType.Car) == 0)
					{
						continue;
					}
					ref NetLane reference = ref laneBuffer_[num9];
					if (odrzucaj && loc_[num9].znak >> 16 == znacznik_ && loc_[num9].koszt <= prog)
					{
						num9 = reference.m_nextLane;
						continue;
					}
					if (!jestB) { b = PozPrev(ref prevLane, connectOffset); jestB = true; }
					BufferItem item2 = default;
					float num11 = Odl(((direction & NetInfo.Direction.Forward) == 0) ? reference.m_bezier.a : reference.m_bezier.d, b);
					if (flag2)
					{
						num11 *= 2f;
					}
					if (ticketCost != 0 && reference.m_ticketCost != 0)
					{
						num11 *= 10f;
					}
					float num12 = Predkosc(num9, lane);
					if (!(num12 > 0f))
					{
						num12 = 1f;
					}
					float num13 = num11 / ((prevMaxSpeed + num12) * 0.5f * maxLength_);
					if (!enableAdvancedAI && !stablePath_ && (reference.m_flags & 0x80) != 0)
					{
						int firstTarget = reference.m_firstTarget;
						int lastTarget = reference.m_lastTarget;
						num13 *= (float)new Randomizer(pathFindIndex_ ^ num9).Int32(1000, (lastTarget - firstTarget + 2) * 1000) * 0.001f;
					}
					if (!stablePath_ && (lane.m_vehicleType & VehicleInfo.VehicleType.Plane) != 0)
					{
						num13 *= (float)new Randomizer(pathFindIndex_ ^ num9).Int32(10000u) * 0.001f;
					}
					item2.Position.m_segment = nextSegmentId;
					item2.Position.m_lane = (byte)i;
					item2.Position.m_offset = (byte)(((direction & NetInfo.Direction.Forward) != 0) ? 255u : 0u);
					if ((lane.m_laneType & laneType) == 0)
					{
						item2.MethodDistance = 0f;
					}
					else
					{
						item2.MethodDistance = num4 + num11;
					}
					if (lane.m_laneType == NetInfo.LaneType.Pedestrian && !(item2.MethodDistance < globalConf_.PathFinding.MaxWalkingDistance) && !stablePath_)
					{
						num9 = reference.m_nextLane;
						continue;
					}
					if (flag3)
					{
						if (isMiddle && (lane.m_laneType & laneType) == 0 && (item.LanesUsed & NetInfo.LaneType.PublicTransport) != 0 && lane.m_laneType == NetInfo.LaneType.PublicTransport)
						{
							float num14 = (publicTransportTransitionMinPenalty + (float)(int)nextNode.m_maxWaitTime * (1f / 255f) * (publicTransportTransitionMaxPenalty - publicTransportTransitionMinPenalty)) / (0.5f * maxLength_);
							num13 += num14;
						}
						else if ((num9 == startLaneA_ || num9 == startLaneB_) && (item.LanesUsed & (NetInfo.LaneType.Pedestrian | NetInfo.LaneType.PublicTransport)) == NetInfo.LaneType.Pedestrian)
						{
							float num15 = 2f * publicTransportTransitionMaxPenalty / (0.5f * maxLength_);
							num13 += num15;
						}
					}
					float num16 = num13;
					float num17 = num11 / ((prevMaxSpeed + num12) * 0.5f);
					item2.Direction = direction;
					if (num9 == startLaneA_)
					{
						if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetA_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetA_))
						{
							num9 = reference.m_nextLane;
							continue;
						}
						float num18 = CalculateLaneSpeed(num12, startOffsetA_, item2.Position.m_offset, ref nextSegment, lane);
						float num19 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetA_) * (1f / 255f);
						num16 += num19 * nextSegment.m_averageLength / (num18 * maxLength_);
						num17 += num19 * nextSegment.m_averageLength / num18;
					}
					if (num9 == startLaneB_)
					{
						if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetB_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetB_))
						{
							num9 = reference.m_nextLane;
							continue;
						}
						float num20 = CalculateLaneSpeed(num12, startOffsetB_, item2.Position.m_offset, ref nextSegment, lane);
						float num21 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetB_) * (1f / 255f);
						num16 += num21 * nextSegment.m_averageLength / (num20 * maxLength_);
						num17 += num21 * nextSegment.m_averageLength / num20;
					}
					if (!ignoreBlocked_ && (nextSegment.m_flags & NetSegment.Flags.Blocked) != 0 && (lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
					{
						num16 += 0.1f;
						result = true;
						if ((vehicleType2 & VehicleInfo.VehicleType.Plane) != VehicleInfo.VehicleType.None)
						{
							continue;
						}
					}
					item2.LaneId = num9;
					item2.LanesUsed = item.LanesUsed | lane.m_laneType;
					item2.VehiclesUsed = item.VehiclesUsed | lane.m_vehicleType;
					item2.TrafficRand = item.TrafficRand;
					if (enableAdvancedAI)
					{
						float num22 = num6;
						if ((queueItem_.spawned || (num9 != startLaneA_ && num9 != startLaneB_)) && b2 != 0)
						{
							num22 *= 1f + (float)(int)b2 * laneChangingCost * ((b2 > 1) ? globalConf_.AdvancedVehicleAI.MoreThanOneLaneChangingCostFactor : 1f);
						}
						num16 += num22;
					}
					else if (stablePath_)
					{
						float num23 = num6;
						num23 *= (float)(1 + b2);
						num16 += num23;
					}
					if ((lane.m_laneType & laneType) != 0 && (lane.m_vehicleType & vehicleTypes_) != 0 && (Kat(lane) & vehicleCategory_) != VehicleInfo.VehicleCategory.None)
					{
						if (!enableAdvancedAI)
						{
							int firstTarget2 = reference.m_firstTarget;
							int lastTarget2 = reference.m_lastTarget;
							if (laneIndexFromInner < firstTarget2 || laneIndexFromInner >= lastTarget2)
							{
								num16 += Mathf.Max(1f, num11 * 3f - 3f) / ((prevMaxSpeed + num12) * 0.5f * maxLength_);
							}
						}
						if (!transportVehicle_ && lane.m_laneType == NetInfo.LaneType.TransportVehicle)
						{
							num16 += 20f / ((prevMaxSpeed + num12) * 0.5f * maxLength_);
						}
					}
					if ((Kat(lane) & VehicleInfo.VehicleCategory.PublicTransportRoad) != VehicleInfo.VehicleCategory.None && (Kat(lane) & ~VehicleInfo.VehicleCategory.PublicTransportRoad) == VehicleInfo.VehicleCategory.None)
					{
						num16 -= num6 * 0.25f;
					}
					item2.ComparisonValue = num7 + num16;
					item2.Duration = num5 + num17;
					AddBufferItem(ref item2, item.Position);
				}
			}
			else if ((lane.m_laneType & laneType) != 0 && (lane.m_vehicleType & vehicleType) != 0 && (Kat(lane) & vehicleCategory) != VehicleInfo.VehicleCategory.None)
			{
				num8++;
			}
			num9 = laneBuffer_[num9].m_nextLane;
		}
		laneIndexFromInner = num8;
		return result;
	}

	private void ProcessItemPedBicycle(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, float prevMaxSpeed, float prevLaneSpeed, ushort nextSegmentId, ref NetSegment nextSegment, ushort nextNodeId, ref NetNode nextNode, int nextLaneIndex, uint nextLaneId, ref NetLane nextLane, byte connectOffset, byte laneSwitchOffset)
	{
		if ((nextSegment.m_flags & disableMask_) != 0)
		{
			return;
		}
		bool flag = true;
		if (savedGameOptions_.junctionRestrictionsEnabled || savedGameOptions_.timedLightsEnabled)
		{
			bool flag2 = nextNodeId == nextSegment.m_startNode;
			if (flag2 || nextNodeId == nextSegment.m_endNode)
			{
				if (savedGameOptions_.junctionRestrictionsEnabled && item.Position.m_segment == nextSegmentId && !junctionManager.IsPedestrianCrossingAllowed(nextSegmentId, flag2))
				{
					flag = false;
				}
				if (savedGameOptions_.timedLightsEnabled)
				{
					CustomSegmentLights segmentLights = customTrafficLightsManager.GetSegmentLights(nextSegmentId, flag2, add: false);
					if (segmentLights != null && segmentLights.InvalidPedestrianLight)
					{
						return;
					}
				}
			}
		}
		NetInfo info = infos_[nextSegment.m_infoIndex];
		NetInfo info2 = infos_[prevSegment.m_infoIndex];
		int num = info.m_lanes.Length;
		if (nextLaneIndex >= num)
		{
			return;
		}
		NetInfo.Lane obj = info.m_lanes[nextLaneIndex];
		bool flag3 = (nodeBuffer_[nextNodeId].m_flags2 & NetNode.Flags2.EventClosed) != 0;
		bool flag4 = (nextSegment.m_flags2 & NetSegment.Flags2.EventClosed) != 0;
		if ((obj.m_laneType == NetInfo.LaneType.Pedestrian) & flag3 & flag4)
		{
			return;
		}
		float num2;
		byte offset;
		NetInfo.LaneType laneType = NetInfo.LaneType.None;
		if (item.Position.m_lane < info2.m_lanes.Length)
		{
			laneType = info2.m_lanes[item.Position.m_lane].m_laneType;
			if ((laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0)
			{
				laneType = NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle;
			}
		}
		float num3 = ((laneType != NetInfo.LaneType.PublicTransport) ? prevSegment.m_averageLength : prevLane.m_length);
		float num4 = (float)Mathf.Abs(laneSwitchOffset - item.Position.m_offset) * (1f / 255f) * num3;
		float num5 = item.MethodDistance + num4;
		float num6 = item.ComparisonValue + num4 / (prevLaneSpeed * maxLength_);
		float num7 = item.Duration + num4 / prevMaxSpeed;
		if (!ignoreCost_)
		{
			int ticketCost = prevLane.m_ticketCost;
			if (ticketCost != 0)
			{
				num6 += (float)(ticketCost * pathRandomizer_.Int32(2000u)) * 3.9215686E-07f;
			}
		}
		NetInfo.Lane lane = info.m_lanes[nextLaneIndex];
		if (loc_[nextLaneId].znak >> 16 == znacznik_ && loc_[nextLaneId].koszt <= num6 * 0.9999f) return;
		if (nextSegmentId == item.Position.m_segment)
		{
			Vector3 b = PozPrev(ref prevLane, laneSwitchOffset);
			num2 = Odl(nextLane.CalculatePosition((float)(int)connectOffset * (1f / 255f)), b);
			offset = connectOffset;
		}
		else
		{
			byte b2 = (byte)((nextNodeId != nextSegment.m_startNode) ? 1u : 2u);
			num2 = Odl(b: PozPrev(ref prevLane, laneSwitchOffset), a: ((b2 & 1) == 0) ? nextLane.m_bezier.a : nextLane.m_bezier.d);
			offset = (byte)(((b2 & 1) != 0) ? 255u : 0u);
		}
		BufferItem item2 = new BufferItem
		{
			Position =
			{
				m_segment = nextSegmentId,
				m_lane = (byte)nextLaneIndex,
				m_offset = offset
			}
		};
		if (!flag && lane.m_laneType == NetInfo.LaneType.Pedestrian)
		{
			return;
		}
		if ((lane.m_laneType & laneType) == 0)
		{
			item2.MethodDistance = 0f;
		}
		else
		{
			if (FloatUtil.IsZero(item.MethodDistance))
			{
				num6 += 100f / (0.25f * maxLength_);
			}
			item2.MethodDistance = num5 + num2;
		}
		if (lane.m_laneType == NetInfo.LaneType.Pedestrian && !(item2.MethodDistance < globalConf_.PathFinding.MaxWalkingDistance) && !stablePath_)
		{
			return;
		}
		float num8 = Predkosc(nextLaneId, lane);
		if (!(num8 > 0f))
		{
			num8 = 1f;
		}
		float num9 = num2 / ((prevMaxSpeed + num8) * 0.25f * maxLength_);
		float num10 = num2 / ((prevMaxSpeed + num8) * 0.5f);
		item2.Direction = (((nextSegment.m_flags & NetSegment.Flags.Invert) != 0) ? NetInfo.InvertDirection(lane.m_finalDirection) : lane.m_finalDirection);
		if (nextLaneId == startLaneA_)
		{
			if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetA_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetA_))
			{
				return;
			}
			float num11 = CalculateLaneSpeed(num8, startOffsetA_, item2.Position.m_offset, ref nextSegment, lane);
			float num12 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetA_) * (1f / 255f);
			num9 += num12 * nextSegment.m_averageLength / (num11 * maxLength_);
			num10 += num12 * nextSegment.m_averageLength / num11;
		}
		if (nextLaneId == startLaneB_)
		{
			if (((item2.Direction & NetInfo.Direction.Forward) == 0 || item2.Position.m_offset < startOffsetB_) && ((item2.Direction & NetInfo.Direction.Backward) == 0 || item2.Position.m_offset > startOffsetB_))
			{
				return;
			}
			float num13 = CalculateLaneSpeed(num8, startOffsetB_, item2.Position.m_offset, ref nextSegment, lane);
			float num14 = (float)Mathf.Abs(item2.Position.m_offset - startOffsetB_) * (1f / 255f);
			num9 += num14 * nextSegment.m_averageLength / (num13 * maxLength_);
			num10 += num14 * nextSegment.m_averageLength / num13;
		}
		item2.ComparisonValue = num6 + num9;
		item2.Duration = num7 + num10;
		item2.LaneId = nextLaneId;
		item2.LanesUsed = item.LanesUsed | lane.m_laneType;
		item2.VehiclesUsed = item.VehiclesUsed | lane.m_vehicleType;
		item2.TrafficRand = item.TrafficRand;
		AddBufferItem(ref item2, item.Position);
	}

	private bool ProcessItemRouted(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, float prevMaxSpeed, float prevLaneSpeed, bool enableAdvancedAI, float laneChangingCost, float segmentSelectionCost, float laneSelectionCost, ushort nextNodeId, ref NetNode nextNode, bool isMiddle, ref SegmentRoutingData prevSegmentRouting, LaneTransitionData[] transitions, byte connectOffset, int prevInnerSimilarLaneIndex, PathUnit.SimulationFlags simulationFlags)
	{

		if (transitions == null)
		{
			return false;
		}
		ushort segment = item.Position.m_segment;
		int lane = item.Position.m_lane;
		NetInfo info = infos_[prevSegment.m_infoIndex];
		if (lane >= info.m_lanes.Length)
		{
			return false;
		}
		NetInfo.Lane lane2 = info.m_lanes[item.Position.m_lane];
		bool flag = CanUseLane(segment, info, lane, lane2, item.LaneId);
		if (!flag && savedGameOptions_.vehicleRestrictionsAggression == VehicleRestrictionsAggression.Strict)
		{
			return false;
		}
		bool flag2 = isLaneArrowObeyingEntity_ && nextNode.Info.m_class.m_service != ItemClass.Service.Beautification && (nextNode.m_flags & NetNode.Flags.Untouchable) == 0;
		bool flag3 = (lane2.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0 && (lane2.m_vehicleType & VehicleInfo.VehicleType.Car) != 0;
		bool flag4 = false;
		if ((vehicleTypes_ & (VehicleInfo.VehicleType.Tram | VehicleInfo.VehicleType.Monorail | VehicleInfo.VehicleType.Trolleybus)) == 0)
		{
			bool flag5 = (nextNode.m_flags & (NetNode.Flags.End | NetNode.Flags.OneWayOut)) != 0;
			if (savedGameOptions_.junctionRestrictionsEnabled)
			{
				bool flag6 = nextNodeId == prevSegment.m_startNode;
				bool flag7 = (flag6 ? prevSegmentRouting.startNodeOutgoingOneWay : prevSegmentRouting.endNodeOutgoingOneWay);
				flag4 = (isRoadVehicle_ & flag3) && (!isHeavyVehicle_ | flag5) && !flag7 && junctionManager.IsUturnAllowed(segment, flag6);
			}
			else
			{
				flag4 = flag5;
			}
		}
		if (!flag)
		{
			laneSelectionCost *= VehicleRestrictionsManager.PATHFIND_PENALTIES[(int)savedGameOptions_.vehicleRestrictionsAggression];
		}
		if (((savedGameOptions_.preferOuterLane && isHeavyVehicle_ && isRoadVehicle_) & flag3) && prevSegmentRouting.highway && lane2.m_similarLaneCount > 1 && pathRandomizer_.Int32(globalConf_.PathFinding.HeavyVehicleInnerLanePenaltySegmentSel) == 0)
		{
			float num = (float)routingManager.CalcOuterSimilarLaneIndex(lane2) / (float)(lane2.m_similarLaneCount - 1);
			laneSelectionCost *= 1f + globalConf_.PathFinding.HeavyVehicleMaxInnerLanePenalty * num;
		}

		bool flag8 = false;
		bool flag9 = false;
		for (int i = 0; i < transitions.Length; i++)
		{
			ushort segmentId = transitions[i].segmentId;
			if (segmentId == 0 || transitions[i].type == LaneEndTransitionType.Invalid)
			{
				continue;
			}
			LaneEndTransitionGroup laneEndTransitionGroup = grupa_;
			if ((transitions[i].group & laneEndTransitionGroup) == 0)
			{
				continue;
			}
			if (segmentId == segment)
			{
				if (!flag4)
				{
					continue;
				}
				flag9 = true;
			}
			if ((!((!isRoadVehicle_ || (queueItem_.spawned && (queueItem_.vehicleType & (ExtVehicleType.PublicTransport | ExtVehicleType.Emergency)) == 0) || (transitions[i].laneId != startLaneA_ && transitions[i].laneId != startLaneB_)) & flag2) || transitions[i].type != LaneEndTransitionType.Relaxed) && ProcessItemCosts(ref item, ref prevSegment, ref prevLane, prevMaxSpeed, prevLaneSpeed, enableAdvancedAI, laneChangingCost, nextNodeId, ref nextNode, isMiddle, segmentId, ref segmentBuffer_[segmentId], segmentSelectionCost, laneSelectionCost, transitions[i].laneIndex, transitions[i].laneId, transitions[i].distance, ref prevInnerSimilarLaneIndex, connectOffset, enableVehicle: true, enablePedestrian: false, simulationFlags))
			{
				flag8 = true;
			}
		}
		if (flag8)
		{
			return !flag9;
		}
		return false;
	}

	private float CalculateLaneSpeed(float maxSpeed, byte startOffset, byte endOffset, ref NetSegment segment, NetInfo.Lane laneInfo)
	{
		NetInfo.Direction direction = (((segment.m_flags & NetSegment.Flags.Invert) == 0) ? laneInfo.m_finalDirection : NetInfo.InvertDirection(laneInfo.m_finalDirection));
		if ((direction & NetInfo.Direction.Avoid) == 0)
		{
			if (maxSpeed > 0f)
			{
				return maxSpeed;
			}
			return 1f;
		}
		if (endOffset > startOffset && direction == NetInfo.Direction.AvoidForward)
		{
			if (maxSpeed > 0f)
			{
				return maxSpeed * 0.1f;
			}
			return 0.1f;
		}
		if (endOffset < startOffset && direction == NetInfo.Direction.AvoidBackward)
		{
			if (maxSpeed > 0f)
			{
				return maxSpeed * 0.1f;
			}
			return 0.1f;
		}
		if (maxSpeed > 0f)
		{
			return maxSpeed * 0.2f;
		}
		return 0.2f;
	}

	private void GetLaneDirection(PathUnit.Position pathPos, out NetInfo.Direction direction, out NetInfo.LaneType laneType, out VehicleInfo.VehicleType vehicleType)
	{
		ref NetSegment reference = ref segmentBuffer_[pathPos.m_segment];
		NetInfo info = infos_[reference.m_infoIndex];
		if (info.m_lanes.Length > pathPos.m_lane)
		{
			direction = info.m_lanes[pathPos.m_lane].m_finalDirection;
			laneType = info.m_lanes[pathPos.m_lane].m_laneType;
			vehicleType = info.m_lanes[pathPos.m_lane].m_vehicleType;
			if ((reference.m_flags & NetSegment.Flags.Invert) != 0)
			{
				direction = NetInfo.InvertDirection(direction);
			}
		}
		else
		{
			direction = NetInfo.Direction.None;
			laneType = NetInfo.LaneType.None;
			vehicleType = VehicleInfo.VehicleType.None;
		}
	}

	private bool CanUseLane(ushort segmentId, NetInfo segmentInfo, int laneIndex, NetInfo.Lane laneInfo, uint laneId)
	{
		if (!savedGameOptions_.vehicleRestrictionsEnabled || queueItem_.vehicleType == ExtVehicleType.None || queueItem_.vehicleType == ExtVehicleType.Tram || queueItem_.vehicleType == ExtVehicleType.Trolleybus || (laneInfo.m_vehicleType & (VehicleInfo.VehicleType.Car | VehicleInfo.VehicleType.Train)) == 0)
		{
			return true;
		}
		if (startLaneA_ == laneId || startLaneB_ == laneId || endLaneA_ == laneId || endLaneB_ == laneId)
		{
			return true;
		}
		return (vehicleRestrictionsManager.GetAllowedVehicleTypes(segmentId, segmentInfo, (uint)laneIndex, laneInfo, VehicleRestrictionsMode.Configured) & allowedPathVehicleTypes_) != 0;
	}

	private ExtVehicleType VehicleTypesToMixedCargoExtVehicle(VehicleInfo.VehicleType vehicleTypes)
	{
		ExtVehicleType extVehicleType = ExtVehicleType.None;
		if ((vehicleTypes & VehicleInfo.VehicleType.Train) != 0)
		{
			extVehicleType |= ExtVehicleType.CargoTrain;
		}
		if ((vehicleTypes & VehicleInfo.VehicleType.Plane) != 0)
		{
			extVehicleType |= ExtVehicleType.CargoPlane;
		}
		if ((vehicleTypes & VehicleInfo.VehicleType.Ship) != 0)
		{
			extVehicleType |= ExtVehicleType.CargoShip;
		}
		return extVehicleType;
	}

	private void CalculateAdvancedAiCostFactors(ref BufferItem item, ref NetSegment prevSegment, ref NetLane prevLane, ushort nextNodeId, ref NetNode nextNode, ref float segmentSelectionCost, ref float laneSelectionCost, ref float laneChangingCost)
	{
		NetInfo info = infos_[prevSegment.m_infoIndex];
		bool flag = (nextNode.m_flags & (NetNode.Flags.Junction | NetNode.Flags.Transition)) == NetNode.Flags.Junction;
		if (flag)
		{
			if (!isHeavyVehicle_ && globalConf_.AdvancedVehicleAI.LaneRandomizationJunctionSel != 0 && pathRandomizer_.Int32(globalConf_.AdvancedVehicleAI.LaneRandomizationJunctionSel) == 0 && pathRandomizer_.Int32((uint)info.m_lanes.Length) == 0)
			{
				laneSelectionCost *= 1f + globalConf_.AdvancedVehicleAI.LaneRandomizationCostFactor;
			}
			segmentSelectionCost *= 1f + globalConf_.AdvancedVehicleAI.JunctionBaseCost;
		}
		bool flag2 = prevSegment.m_startNode == nextNodeId;
		bool flag3 = nextNodeId == prevSegment.m_endNode;
		if (flag2 | flag3)
		{
			NetInfo.Direction direction = (flag2 ? NetInfo.Direction.Forward : NetInfo.Direction.Backward);
			direction = (((prevSegment.m_flags & NetSegment.Flags.Invert) == 0) ? direction : NetInfo.InvertDirection(direction));
			float num = Mathf.Clamp(1f - (float)(int)ruch_[trafficMeasurementManager.GetDirIndex(item.Position.m_segment, direction)].meanSpeed / 10000f + item.TrafficRand, 0f, 1f);
			segmentSelectionCost *= 1f + globalConf_.AdvancedVehicleAI.TrafficCostFactor * num;
			if (((globalConf_.AdvancedVehicleAI.LaneDensityRandInterval > 0f) & flag) && (nextNode.m_flags & (NetNode.Flags.OneWayOut | NetNode.Flags.OneWayIn)) != (NetNode.Flags.OneWayOut | NetNode.Flags.OneWayIn))
			{
				item.TrafficRand = 0.01f * ((float)pathRandomizer_.Int32((uint)globalConf_.AdvancedVehicleAI.LaneDensityRandInterval + 1) - globalConf_.AdvancedVehicleAI.LaneDensityRandInterval / 2f);
			}
			if (globalConf_.AdvancedVehicleAI.LaneChangingJunctionBaseCost > 0f && (nodeBuffer_[flag2 ? prevSegment.m_endNode : prevSegment.m_startNode].m_flags & (NetNode.Flags.Junction | NetNode.Flags.Transition)) == NetNode.Flags.Junction)
			{
				laneChangingCost *= globalConf_.AdvancedVehicleAI.LaneChangingJunctionBaseCost;
			}
			if (globalConf_.AdvancedVehicleAI.LaneChangingBaseMinCost > 0f && globalConf_.AdvancedVehicleAI.LaneChangingBaseMaxCost > globalConf_.AdvancedVehicleAI.LaneChangingBaseMinCost)
			{
				float num2 = (float)pathRandomizer_.Int32(101u) / 100f;
				laneChangingCost *= globalConf_.AdvancedVehicleAI.LaneChangingBaseMinCost + num2 * (globalConf_.AdvancedVehicleAI.LaneChangingBaseMaxCost - globalConf_.AdvancedVehicleAI.LaneChangingBaseMinCost);
			}
		}
	}

	private bool BelongsToFerryNetwork(ref NetNode node)
	{
		for (int i = 0; i < 8; i++)
		{
			ushort segment = node.GetSegment(i);
			if (segment != 0)
			{
				NetInfo info = infos_[segmentBuffer_[segment].m_infoIndex];
				if (!(info == null) && (info.m_vehicleTypes & VehicleInfo.VehicleType.Ferry) == 0)
				{
					return false;
				}
			}
		}
		return true;
	}
}

// Podmiana w grze: najpierw porównanie (stary i nowy sposób liczą te same trasy), potem – gdy trasy zgodne – sam nowy.
internal static class SzybkieTrasy
{
	internal static bool Wlaczone = true;
	const int PROBA = 2000, CO_KTORA = 3;
	static volatile int tryb;   // 0 wyłączone, 2 nowe liczenie
	static bool kontrola;   // tylko u nas (plik Watki_kontrola.txt): na pauzie porównuje trasy z oryginałem
	static FieldInfo predkosci;
	static AccessTools.FieldRef<CustomPathFind, PathUnitQueueItem> poleElementu;
	static AccessTools.FieldRef<CustomPathFind, uint> poleIndeksu;
	[ThreadStatic] static Stan stan;
	sealed class Stan
	{
		internal SilnikTras S; internal int licznik; internal uint indeks;
		internal readonly List<PathUnit.Position> trasa = new List<PathUnit.Position>(256), druga = new List<PathUnit.Position>(256);
		internal bool jest, poOryginale, proba; internal float dlugosc; internal long t0; internal PathUnitQueueItem q; internal PathUnit kopia; internal uint klatka;
	}
	static int porownan, zgodnych, zgodnychDlugosc, powtorka, powtorkaZgodna, opisow;
	static long tStary, tNowy, tPodmiana, krokiPodmiana; static int ilePodmiana;

	internal static void Zastosuj(Harmony h)
	{
		if (!Wlaczone) return;
		const BindingFlags B = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		var typ = typeof(CustomPathFind);
		var wersja = typ.Assembly.GetName().Version;
		if (wersja.Major != 11 || wersja.Minor != 9 || wersja.Build != 4) { Debug.Log("[Watki] szybkie trasy TM:PE: nieznana wersja TM:PE " + wersja + ", zostaje oryginał"); return; }
		foreach (var m in typ.GetMethods(B))
		{
			var info = Harmony.GetPatchInfo(m);
			if (info == null) continue;
			foreach (var o in info.Owners) if (o != h.Id) { Debug.Log("[Watki] szybkie trasy TM:PE: wyłączone, inny mod zmienia " + m.Name + " (" + o + ")"); return; }
		}
		predkosci = typeof(SpeedLimitManager).GetField("cachedLaneSpeedLimits_", B);
		poleElementu = AccessTools.FieldRefAccess<CustomPathFind, PathUnitQueueItem>("queueItem_");
		poleIndeksu = AccessTools.FieldRefAccess<CustomPathFind, uint>("pathFindIndex_");
		if (predkosci == null) { Debug.Log("[Watki] szybkie trasy TM:PE: nieznana wersja TM:PE"); return; }
		var szukanie = typ.GetMethod("PathFindImplementation", B);
		h.Patch(szukanie, prefix: new HarmonyMethod(typeof(SzybkieTrasy), nameof(Pre)) { priority = Priority.Low },
			postfix: new HarmonyMethod(typeof(SzybkieTrasy), nameof(Post)));
		kontrola = System.IO.File.Exists(System.IO.Path.Combine(ColossalFramework.IO.DataLocation.localApplicationData, "Watki_kontrola.txt"));
		tryb = 2;
		Debug.Log("[Watki] szybkie trasy TM:PE: włączone (TM:PE " + typ.Assembly.GetName().Version + ")" + (kontrola ? ", kontrola tras na pauzie" : ""));
	}

	static void Wylacz(Exception e) { tryb = 0; Debug.LogError("[Watki] szybkie trasy TM:PE wyłączone – błąd: " + e); }

	static Stan Moj() { return stan ?? (stan = new Stan { S = new SilnikTras(predkosci) }); }

	static bool Pre(CustomPathFind __instance, uint unit, ref PathUnit data)
	{
		if (tryb != 2 || !TrasyTmpe.Wlaczone) return true;
		try
		{
			var s = Moj();
			s.proba = false;
			if (kontrola && porownan < PROBA)
			{
				var sm = Singleton<SimulationManager>.instance;
				if (sm.SimulationPaused && sm.m_currentFrameIndex == s.klatka && ++s.licznik % CO_KTORA == 0)
				{
					s.proba = true;
					s.indeks = (poleIndeksu(__instance) + 1) & 0x7FFF;
					s.q = poleElementu(__instance);
					s.poOryginale = (s.licznik / CO_KTORA & 1) != 0;
					s.kopia = data;   // oryginał nadpisze początek i koniec
					if (!s.poOryginale) Przymierz(s, unit, ref s.kopia);
					s.t0 = System.Diagnostics.Stopwatch.GetTimestamp();
					return true;
				}
				s.klatka = sm.m_currentFrameIndex;
			}
			ref uint idx = ref poleIndeksu(__instance);
			idx = (idx + 1) & 0x7FFF;
			long a = System.Diagnostics.Stopwatch.GetTimestamp();
			s.S.Licz(unit, ref data, poleElementu(__instance), idx);
			Interlocked.Add(ref tPodmiana, System.Diagnostics.Stopwatch.GetTimestamp() - a);
			Interlocked.Increment(ref ilePodmiana);
			return false;
		}
		catch (Exception e) { Wylacz(e); }
		return true;
	}

	static void Przymierz(Stan s, uint unit, ref PathUnit data)
	{
		long a = System.Diagnostics.Stopwatch.GetTimestamp();
		s.jest = s.S.Proba(unit, ref data, s.q, s.indeks, s.trasa, out s.dlugosc);
		Interlocked.Add(ref tNowy, System.Diagnostics.Stopwatch.GetTimestamp() - a);
	}

	static void Post(CustomPathFind __instance, uint unit, ref PathUnit data)
	{
		var s = stan;
		if (tryb != 2 || s == null || !s.proba) return;
		s.proba = false;
		try
		{
			Interlocked.Add(ref tStary, System.Diagnostics.Stopwatch.GetTimestamp() - s.t0);
			var bufor = Singleton<PathManager>.instance.m_pathUnits.m_buffer;
			bool jest = (bufor[unit].m_pathFindFlags & PathUnit.FLAG_READY) != 0;
			float dl = bufor[unit].m_length;
			s.druga.Clear();
			if (jest)
			{
				uint u = unit; int zap = 0;
				while (u != 0 && ++zap < 10000)
				{
					int n = bufor[u].m_positionCount;
					for (int i = 0; i < n; i++) s.druga.Add(bufor[u].GetPosition(i));
					u = bufor[u].m_nextPathUnit;
				}
			}
			if (s.poOryginale) Przymierz(s, unit, ref s.kopia);
			var sm = Singleton<SimulationManager>.instance;
			if (!sm.SimulationPaused || sm.m_currentFrameIndex != s.klatka) return;
			Porownaj(s, unit, jest, dl);
		}
		catch (Exception e) { Wylacz(e); }
	}

	static void Porownaj(Stan s, uint unit, bool jest, float dl)
	{
		bool ok = jest == s.jest;
		if (ok && jest)
		{
			ok = s.trasa.Count == s.druga.Count;
			for (int i = 0; ok && i < s.trasa.Count; i++) ok = SilnikTras.Te(s.trasa[i], s.druga[i]);
		}
		int nr = Interlocked.Increment(ref porownan);
		if (ok) Interlocked.Increment(ref zgodnych);
		else if (Interlocked.Increment(ref opisow) <= 12)
			Debug.Log("[Watki] szybkie trasy: różnica, trasa " + unit + " " + s.q.vehicleType + " – było " + jest + "/" + s.druga.Count + "/" + dl + ", jest " + s.jest + "/" + s.trasa.Count + "/" + s.dlugosc + Roznica(s, unit));
		if (ok && (!jest || dl == s.dlugosc)) Interlocked.Increment(ref zgodnychDlugosc);
		if (nr == PROBA) Debug.Log("[Watki] szybkie trasy TM:PE: koniec porównania, " + Opis());
	}

	static string Roznica(Stan s, uint unit)
	{
		int i = 0, n = Math.Min(s.trasa.Count, s.druga.Count);
		while (i < n && SilnikTras.Te(s.trasa[i], s.druga[i])) i++;
		string o = ", od pozycji " + i;
		if (i < n) o += ": było " + s.druga[i].m_segment + "/" + s.druga[i].m_lane + "/" + s.druga[i].m_offset + ", jest " + s.trasa[i].m_segment + "/" + s.trasa[i].m_lane + "/" + s.trasa[i].m_offset;
		var pierwsza = new List<PathUnit.Position>(s.trasa); bool jest; float dl;
		jest = s.S.Proba(unit, ref s.kopia, s.q, s.indeks, s.trasa, out dl);
		bool ta = jest == s.jest && pierwsza.Count == s.trasa.Count;
		for (int k = 0; ta && k < pierwsza.Count; k++) ta = SilnikTras.Te(pierwsza[k], s.trasa[k]);
		return o + (ta ? ", powtórka nasza taka sama" : ", powtórka nasza INNA (zmiana w mieście)") + (s.poOryginale ? ", po" : ", przed");
	}

	static string Opis()
	{
		double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		return "porównanych " + porownan + ", identycznych " + zgodnych + " (" + (100.0 * zgodnych / Math.Max(1, porownan)).ToString("F2") + "%, z długością " + zgodnychDlugosc + "), stary sposób śr. "
			+ (tStary * ms / Math.Max(1, porownan)).ToString("F2") + " ms/trasę, nowy " + (tNowy * ms / Math.Max(1, porownan)).ToString("F2") + " ms/trasę";
	}

	internal static void Loguj()
	{
		if (kontrola && porownan > 0) Debug.Log("[Watki] szybkie trasy TM:PE: " + Opis());
		if (tryb == 2)
		{
			int n = Interlocked.Exchange(ref ilePodmiana, 0); long t = Interlocked.Exchange(ref tPodmiana, 0);
			Debug.Log("[Watki] szybkie trasy TM:PE: policzonych " + n + ", śr. " + (t * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, n)).ToString("F2") + " ms/trasę");
		}
	}
}
}
