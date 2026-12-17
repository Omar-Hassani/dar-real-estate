import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import {
  ArrowLeft, ArrowRight, ArrowUpDown, Bath, BadgeCheck, Banknote, Bed, Bell, Bookmark, Building2, Calendar, Camera,
  Car, Check, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Clock, CloudOff, Compass, Droplet, Expand, Eye,
  FileCheck, Flag, Globe, GripVertical, Heart, House, ImageOff, Images, Info, KeyRound, Layers, LayoutGrid, List,
  LocateFixed, Lock, LogOut, LucideAngularModule, LucideIconData, Mail, Map, MapPin, Menu, MessageCircle, Monitor,
  Moon, Paintbrush, Pencil, Phone, Plus, RefreshCw, Ruler, Search, Settings, Share2, Shield, ShieldCheck,
  SlidersHorizontal, Smartphone, Sofa, Star, Sun, Trash2, TriangleAlert, Upload, User, Users, X, Zap, ChartColumn,
  Warehouse, Store, Trees, BriefcaseBusiness, Building, LandPlot, Umbrella, ArrowUpNarrowWide,
  Bus, Flame, CookingPot, Leaf, Waves, Snowflake, Wifi, Fence, Sunset, Landmark, TreePine, Copy, Link, ExternalLink,
  Hash, Award, CalendarDays, DoorOpen, Tag, ArrowDownUp, Send, MessagesSquare, Paperclip, CheckCheck, EllipsisVertical,
  Archive, ArchiveRestore, Ban
} from 'lucide-angular';

/** Icon names used in the app → Lucide data (tree-shaken: only these icons are bundled). */
const ICONS = {
  'arrow-left': ArrowLeft, 'arrow-right': ArrowRight, 'arrow-up-down': ArrowUpDown, bath: Bath, 'badge-check': BadgeCheck,
  banknote: Banknote, bed: Bed, bell: Bell, bookmark: Bookmark, building: Building2, calendar: Calendar, camera: Camera,
  car: Car, check: Check, 'chevron-down': ChevronDown, 'chevron-left': ChevronLeft, 'chevron-right': ChevronRight,
  'circle-check': CircleCheck, clock: Clock, 'cloud-off': CloudOff, compass: Compass, droplet: Droplet, expand: Expand,
  eye: Eye, 'file-check': FileCheck, flag: Flag, globe: Globe, grip: GripVertical, heart: Heart, home: House,
  'image-off': ImageOff, images: Images, info: Info, key: KeyRound, layers: Layers, grid: LayoutGrid, list: List,
  locate: LocateFixed, lock: Lock, logout: LogOut, mail: Mail, map: Map, 'map-pin': MapPin, menu: Menu,
  whatsapp: MessageCircle, monitor: Monitor, moon: Moon, brush: Paintbrush, pencil: Pencil, phone: Phone, plus: Plus,
  refresh: RefreshCw, ruler: Ruler, search: Search, settings: Settings, share: Share2, shield: Shield,
  'shield-check': ShieldCheck, sliders: SlidersHorizontal, smartphone: Smartphone, sofa: Sofa, star: Star, sun: Sun,
  trash: Trash2, alert: TriangleAlert, upload: Upload, user: User, users: Users, x: X, zap: Zap, chart: ChartColumn,
  floor: ArrowUpNarrowWide, copy: Copy, link: Link, 'external-link': ExternalLink, hash: Hash, award: Award,
  'calendar-days': CalendarDays, door: DoorOpen, tag: Tag, send: Send, chat: MessagesSquare, paperclip: Paperclip,
  'check-check': CheckCheck, more: EllipsisVertical, archive: Archive, unarchive: ArchiveRestore, ban: Ban,
  // amenities (icon names stored in the database)
  balcony: Fence, briefcase: BriefcaseBusiness, bus: Bus, city: Landmark, elevator: ArrowDownUp, fire: Flame,
  kitchen: CookingPot, leaf: Leaf, pool: Waves, snowflake: Snowflake, store: Store, terrace: Sunset, tree: TreePine,
  'umbrella-beach': Umbrella, wifi: Wifi,
  // property types (by slug)
  apartment: Building2, 'arabic-house': House, villa: Building, land: LandPlot, shop: Store, office: BriefcaseBusiness,
  farm: Trees, chalet: Umbrella, warehouse: Warehouse
} satisfies Record<string, LucideIconData>;

export type IconName = keyof typeof ICONS;

/** Icons whose meaning is a direction: mirrored in RTL. Meaning icons (phone, heart...) are never mirrored. */
const DIRECTIONAL = new Set<IconName>(['arrow-left', 'arrow-right', 'chevron-left', 'chevron-right', 'logout']);

@Component({
  selector: 're-icon',
  imports: [LucideAngularModule],
  templateUrl: './icon.html',
  styleUrl: './icon.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Icon {
  readonly name = input.required<IconName | string>();
  readonly size = input(18);
  readonly strokeWidth = input(1.8);

  protected readonly data = computed(() => ICONS[this.name() as IconName] ?? ICONS.home);
  protected readonly directional = computed(() => DIRECTIONAL.has(this.name() as IconName));
}
